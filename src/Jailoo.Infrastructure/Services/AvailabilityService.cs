using System.Globalization;
using Jailoo.Application.Availability;
using Jailoo.Application.Catalog;
using Jailoo.Application.Common;
using Jailoo.Application.Pricing;
using Jailoo.Domain.Common;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

public class AvailabilityService(AppDbContext db) : IAvailabilityService
{
    public async Task<IReadOnlyDictionary<Guid, UnitState>> LoadUnitStatesAsync(
        IReadOnlyCollection<Guid> unitIds, DatePeriod stay, CancellationToken ct)
    {
        var result = new Dictionary<Guid, UnitState>();
        if (unitIds.Count == 0) return result;
        var ids = unitIds.ToList();
        var from = stay.From;
        var to = stay.To;

        var units = await db.Units.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new
            {
                u.Id, u.IsActive, u.CapacityAdults, u.CapacityChildren, u.BasePrice,
                u.NameRu, u.NameKy, u.PropertyId,
                PartnerId = u.Property!.PartnerId,
                LocationId = u.Property!.LocationId,
                PropNameRu = u.Property!.NameRu,
                PropNameKy = u.Property!.NameKy,
                PropType = u.Property!.Type,
                Verified = u.Property!.VerifiedAt != null,
                Published = u.Property!.IsPublished && u.Property!.Location!.IsPublished
                            && u.Property!.Partner!.Status == PartnerStatus.Active
            })
            .ToListAsync(ct);

        var blocked = await db.BlockedDates.AsNoTracking()
            .Where(b => ids.Contains(b.UnitId) && b.DateFrom < to && b.DateTo > from)
            .Select(b => new { b.UnitId, b.DateFrom, b.DateTo })
            .ToListAsync(ct);

        // Занимают даты: paid/confirmed/completed и pending_payment, пока не истёк expires_at.
        var now = DateTimeOffset.UtcNow;
        var busy = await db.BookingItems.AsNoTracking()
            .Where(i => i.IsActive && i.UnitId != null && ids.Contains(i.UnitId.Value)
                        && i.DateFrom < to && i.DateTo > from
                        && (i.Booking!.Status == BookingStatus.Paid
                            || i.Booking.Status == BookingStatus.Confirmed
                            || i.Booking.Status == BookingStatus.Completed
                            || (i.Booking.Status == BookingStatus.PendingPayment && i.Booking.ExpiresAt > now)))
            .Select(i => new { UnitId = i.UnitId!.Value, i.DateFrom, i.DateTo })
            .ToListAsync(ct);

        // Тарифы, пересекающиеся с периодом (DateFrom/DateTo тарифа — оба включительно).
        var rates = await db.Rates.AsNoTracking()
            .Where(r => ids.Contains(r.UnitId) && r.DateFrom < to && r.DateTo >= from)
            .Select(r => new { r.UnitId, Info = new RateInfo(r.DateFrom, r.DateTo, r.PricePerNight, r.MinNights) })
            .ToListAsync(ct);

        foreach (var u in units)
        {
            var input = new UnitAvailabilityInput(
                u.IsActive, u.Published, u.CapacityAdults, u.CapacityChildren,
                blocked.Where(b => b.UnitId == u.Id).Select(b => new DatePeriod(b.DateFrom, b.DateTo)).ToList(),
                busy.Where(b => b.UnitId == u.Id).Select(b => new DatePeriod(b.DateFrom, b.DateTo)).ToList(),
                rates.Where(r => r.UnitId == u.Id).Select(r => r.Info).ToList());

            result[u.Id] = new UnitState(u.Id, u.PartnerId, u.PropertyId, u.LocationId, u.BasePrice,
                u.NameRu, u.NameKy, u.PropNameRu, u.PropNameKy, u.PropType, u.Verified, input);
        }
        return result;
    }

    public async Task<IReadOnlyList<SearchResultDto>> SearchAsync(SearchQuery q, string lang, CancellationToken ct)
    {
        var stay = StayValidator.Validate(q.CheckIn, q.CheckOut, q.Adults, q.Children, Clock.Today);
        var nights = stay.To.DayNumber - stay.From.DayNumber;

        var cand = db.Units.AsNoTracking().Where(u => u.IsActive
            && u.Property!.IsPublished && u.Property.Location!.IsPublished
            && u.Property.Partner!.Status == PartnerStatus.Active);

        if (!string.IsNullOrWhiteSpace(q.Location))
        {
            var slug = q.Location.Trim().ToLowerInvariant();
            cand = cand.Where(u => u.Property!.Location!.Slug == slug);
        }
        if (!string.IsNullOrWhiteSpace(q.Type))
        {
            if (!EnumExtensions.TryParseSnake<PropertyType>(q.Type, out var type))
                throw new ValidationException("type_invalid", "type");
            cand = cand.Where(u => u.Property!.Type == type);
        }

        var ids = await cand.Select(u => u.Id).ToListAsync(ct);
        var states = await LoadUnitStatesAsync(ids, stay, ct);

        var found = new List<(UnitState St, int Total)>();
        foreach (var st in states.Values)
        {
            if (AvailabilityRules.Check(st.Input, stay, q.Adults, q.Children) != AvailabilityResult.Available) continue;
            var total = PricingService.StayPrice(st.BasePrice, st.Input.Rates, stay.From, stay.To);
            if (q.PriceMax is { } max && total > (long)max * nights) continue;
            found.Add((st, total));
        }

        var covers = await PhotoQueries.CoversAsync(db, PhotoOwnerType.Property,
            found.Select(f => f.St.PropertyId).Distinct().ToList(), ct);

        return found.OrderBy(f => f.Total).ThenBy(f => f.St.PropertyNameRu)
            .Select(f => new SearchResultDto(
                f.St.UnitId, L.Pick(lang, f.St.UnitNameRu, f.St.UnitNameKy),
                f.St.PropertyId, L.Pick(lang, f.St.PropertyNameRu, f.St.PropertyNameKy),
                f.St.PropertyType.ToSnake(), f.St.Verified, f.St.Input.CapacityAdults, f.St.Input.CapacityChildren,
                nights, f.Total, (int)Math.Round((double)f.Total / nights), covers.GetValueOrDefault(f.St.PropertyId)))
            .ToList();
    }

    public async Task<IReadOnlyList<CalendarDayDto>> GetCalendarAsync(Guid unitId, string? month, CancellationToken ct)
    {
        month ??= Clock.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (!DateTime.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m))
            throw new ValidationException("month_invalid", "month");

        var first = DateOnly.FromDateTime(m);
        var next = first.AddMonths(1);
        var states = await LoadUnitStatesAsync(new[] { unitId }, new DatePeriod(first, next), ct);
        if (!states.TryGetValue(unitId, out var st) || !st.Input.UnitActive || !st.Input.PropertyPublished)
            throw new NotFoundException();

        var today = Clock.Today;
        var days = new List<CalendarDayDto>();
        for (var d = first; d < next; d = d.AddDays(1))
        {
            var day = d;
            var occupied = st.Input.BlockedPeriods.Any(p => p.From <= day && day < p.To)
                           || st.Input.ActiveBookingPeriods.Any(p => p.From <= day && day < p.To);
            days.Add(new CalendarDayDto(day, !occupied && day >= today,
                PricingService.NightPrice(st.BasePrice, st.Input.Rates, day)));
        }
        return days;
    }
}
