using System.Text.Json;
using Jailoo.Application.Common;
using Jailoo.Application.Cabinet;
using Jailoo.Domain.Common;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

/// <summary>
/// Кабинет хозяина: свои брони, объекты, юниты, тарифы, закрытие дат, услуги.
/// Хозяин определяется по пользователю (partners.profile_id). Чужие данные = 404.
/// </summary>
public class PartnerCabinetService(AppDbContext db)
{
    private async Task<Guid> PartnerIdAsync(Guid userId, CancellationToken ct)
    {
        var p = await db.Partners.AsNoTracking().Where(x => x.ProfileId == userId)
            .Select(x => new { x.Id, x.Status }).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("not_a_partner");
        if (p.Status == PartnerStatus.Blocked) throw new ForbiddenException("partner_blocked");
        return p.Id;
    }

    private async Task EnsureUnitAsync(Guid partnerId, Guid unitId, CancellationToken ct)
    {
        if (!await db.Units.AnyAsync(u => u.Id == unitId && u.Property!.PartnerId == partnerId, ct))
            throw new NotFoundException();
    }

    // ------------------------------------------------------------------ профиль

    public async Task<PartnerProfileDto> GetProfileAsync(Guid userId, CancellationToken ct)
    {
        var p = await db.Partners.AsNoTracking().FirstOrDefaultAsync(x => x.ProfileId == userId, ct)
                ?? throw new NotFoundException("not_a_partner");
        return new PartnerProfileDto(p.Id, p.DisplayName, p.Phone, p.Status.ToSnake(),
            p.CommissionRateBp, p.IntroRateBp, p.IntroUntil, p.TelegramChatId != null);
    }

    // ------------------------------------------------------------------ брони

    public async Task<PagedResult<PartnerBookingListItemDto>> ListBookingsAsync(
        Guid userId, PartnerBookingsQuery q, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);

        var query = db.Bookings.AsNoTracking()
            .Where(b => b.Status != BookingStatus.PendingPayment && b.Status != BookingStatus.Expired
                        && b.Items.Any(i => i.PartnerId == pid));

        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            if (!EnumExtensions.TryParseSnake<BookingStatus>(q.Status, out var status) || !PartnerRules.IsVisibleToPartner(status))
                throw new ValidationException("status_invalid", "status");
            query = query.Where(b => b.Status == status);
        }
        if (q.From is { } fromDate) query = query.Where(b => b.CheckIn >= fromDate);
        if (q.To is { } toDate) query = query.Where(b => b.CheckIn <= toDate);

        var total = await query.CountAsync(ct);
        var rows = await query.Include(b => b.Items)
            .OrderByDescending(b => b.CreatedAt).ThenBy(b => b.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);

        var items = rows.Select(b =>
        {
            var mine = b.Items.Where(i => i.PartnerId == pid).ToList();
            var active = PartnerRules.GuestContactVisible(b.Status);
            var myTotal = mine.Sum(i => i.LineTotal);
            var onSite = active ? PartnerRules.OnSite(b.PaymentMode, myTotal, mine.Sum(i => i.CommissionAmount)) : 0;
            return new PartnerBookingListItemDto(b.Id, b.Code, b.Status.ToSnake(), b.CheckIn, b.CheckOut,
                b.ContactName, active ? b.ContactPhone : null, myTotal, onSite,
                PartnerRules.MyStatus(mine.Select(i => i.PartnerStatus)), b.CreatedAt);
        }).ToList();

        return new PagedResult<PartnerBookingListItemDto>(items, total, page, size);
    }

    public async Task<PartnerBookingDetailDto> GetBookingAsync(Guid userId, Guid bookingId, string lang, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        var b = await db.Bookings.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == bookingId, ct);
        if (b is null || !PartnerRules.IsVisibleToPartner(b.Status) || b.Items.All(i => i.PartnerId != pid))
            throw new NotFoundException();

        var mine = b.Items.Where(i => i.PartnerId == pid).OrderBy(i => i.Kind).ThenBy(i => i.CreatedAt).ToList();
        var nameOf = await BuildNamerAsync(mine, lang, ct);
        var active = PartnerRules.GuestContactVisible(b.Status);
        var myTotal = mine.Sum(i => i.LineTotal);
        var myCommission = mine.Sum(i => i.CommissionAmount);

        var items = mine.Select(i => new PartnerBookingItemDto(i.Kind.ToSnake(), nameOf(i), i.DateFrom, i.DateTo,
            i.Quantity, i.LineTotal, i.CommissionAmount, i.PartnerStatus.ToSnake(),
            i.ServiceDate, i.ServiceTime?.ToString("HH:mm"), i.MeetingPoint, i.Direction?.ToSnake(), i.People)).ToList();

        return new PartnerBookingDetailDto(b.Id, b.Code, b.Status.ToSnake(), b.CheckIn, b.CheckOut, b.Adults, b.Children,
            b.ContactName, active ? b.ContactPhone : null, b.PaymentMode.ToSnake(),
            myTotal, myCommission, active ? PartnerRules.OnSite(b.PaymentMode, myTotal, myCommission) : 0,
            PartnerRules.MyStatus(mine.Select(i => i.PartnerStatus)), items, b.CreatedAt);
    }

    private async Task<Func<BookingItem, string>> BuildNamerAsync(IEnumerable<BookingItem> items, string lang, CancellationToken ct)
    {
        var list = items.ToList();
        var unitIds = list.Where(i => i.UnitId != null).Select(i => i.UnitId!.Value).ToList();
        var serviceIds = list.Where(i => i.ServiceId != null).Select(i => i.ServiceId!.Value).ToList();

        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id))
            .Select(u => new { u.Id, u.NameRu, u.NameKy, PropRu = u.Property!.NameRu, PropKy = u.Property!.NameKy })
            .ToListAsync(ct);
        var services = await db.Services.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToListAsync(ct);

        return i =>
        {
            if (i.UnitId is { } uid && units.FirstOrDefault(x => x.Id == uid) is { } unit)
                return $"{L.Pick(lang, unit.PropRu, unit.PropKy)} — {L.Pick(lang, unit.NameRu, unit.NameKy)}";
            if (i.ServiceId is { } sid && services.FirstOrDefault(x => x.Id == sid) is { } svc)
                return L.Pick(lang, svc.NameRu, svc.NameKy);
            return "";
        };
    }

    // ------------------------------------------------------------------ объекты

    public async Task<IReadOnlyList<PartnerPropertyDto>> ListPropertiesAsync(Guid userId, string lang, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        var props = await db.Properties.AsNoTracking().Include(p => p.Units).Include(p => p.Location)
            .Where(p => p.PartnerId == pid).OrderBy(p => p.CreatedAt).ToListAsync(ct);
        return props.Select(p => ToDto(p, lang)).ToList();
    }

    public async Task<PartnerPropertyDto> CreatePropertyAsync(Guid userId, PropertyInput input, string lang, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);

        if (input.LocationId is not { } locationId
            || !await db.Locations.AnyAsync(l => l.Id == locationId && l.IsPublished, ct))
            throw new ValidationException("location_invalid", "locationId");
        if (!EnumExtensions.TryParseSnake<PropertyType>(input.Type, out var type))
            throw new ValidationException("type_invalid", "type");

        var p = new Property
        {
            PartnerId = pid,
            LocationId = locationId,
            Type = type,
            NameRu = PartnerRules.RequiredName(input.NameRu, "nameRu"),
            NameKy = PartnerRules.OptionalName(input.NameKy, "nameKy"),
            DescriptionRu = PartnerRules.Description(input.DescriptionRu, "descriptionRu"),
            DescriptionKy = PartnerRules.Description(input.DescriptionKy, "descriptionKy"),
            AmenitiesJson = JsonSerializer.Serialize(PartnerRules.Amenities(input.Amenities)),
            CancellationDays = input.CancellationDays is { } days ? PartnerRules.CancellationDays(days) : 7,
            IsPublished = false, // в каталог попадает после проверки админом
        };
        db.Properties.Add(p);
        await db.SaveChangesAsync(ct);
        return await LoadPropertyAsync(pid, p.Id, lang, ct);
    }

    public async Task<PartnerPropertyDto> UpdatePropertyAsync(Guid userId, Guid propertyId, PropertyInput input, string lang, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        var p = await db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId && x.PartnerId == pid, ct)
                ?? throw new NotFoundException();

        if (input.LocationId is { } loc && loc != p.LocationId) throw new ValidationException("location_invalid", "locationId");
        if (input.Type is not null)
        {
            if (!EnumExtensions.TryParseSnake<PropertyType>(input.Type, out var type)) throw new ValidationException("type_invalid", "type");
            p.Type = type;
        }
        if (input.NameRu is not null) p.NameRu = PartnerRules.RequiredName(input.NameRu, "nameRu");
        if (input.NameKy is not null) p.NameKy = PartnerRules.OptionalName(input.NameKy, "nameKy");
        if (input.DescriptionRu is not null) p.DescriptionRu = PartnerRules.Description(input.DescriptionRu, "descriptionRu");
        if (input.DescriptionKy is not null) p.DescriptionKy = PartnerRules.Description(input.DescriptionKy, "descriptionKy");
        if (input.Amenities is not null) p.AmenitiesJson = JsonSerializer.Serialize(PartnerRules.Amenities(input.Amenities));
        if (input.CancellationDays is { } days) p.CancellationDays = PartnerRules.CancellationDays(days);

        await db.SaveChangesAsync(ct);
        return await LoadPropertyAsync(pid, p.Id, lang, ct);
    }

    private async Task<PartnerPropertyDto> LoadPropertyAsync(Guid partnerId, Guid propertyId, string lang, CancellationToken ct)
    {
        var p = await db.Properties.AsNoTracking().Include(x => x.Units).Include(x => x.Location)
                    .FirstOrDefaultAsync(x => x.Id == propertyId && x.PartnerId == partnerId, ct)
                ?? throw new NotFoundException();
        return ToDto(p, lang);
    }

    private static PartnerPropertyDto ToDto(Property p, string lang) => new(
        p.Id, p.LocationId, L.Pick(lang, p.Location?.NameRu ?? "", p.Location?.NameKy ?? ""), p.Type.ToSnake(),
        p.NameRu, p.NameKy, p.DescriptionRu, p.DescriptionKy, ParseAmenities(p.AmenitiesJson), p.CancellationDays,
        p.IsPublished, p.VerifiedAt != null,
        p.Units.OrderBy(u => u.CreatedAt).Select(u => ToDto(u)).ToList());

    private static PartnerUnitDto ToDto(Unit u) =>
        new(u.Id, u.NameRu, u.NameKy, u.CapacityAdults, u.CapacityChildren, u.BasePrice, u.IsActive);

    private static IReadOnlyList<string> ParseAmenities(string json)
    {
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? []; }
        catch (JsonException) { return []; }
    }

    // ------------------------------------------------------------------ юниты

    public async Task<PartnerUnitDto> CreateUnitAsync(Guid userId, Guid propertyId, UnitInput input, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        if (!await db.Properties.AnyAsync(p => p.Id == propertyId && p.PartnerId == pid, ct)) throw new NotFoundException();

        var adults = input.CapacityAdults ?? throw new ValidationException("capacity_invalid", "capacityAdults");
        var children = input.CapacityChildren ?? 0;
        var price = input.BasePrice ?? throw new ValidationException("price_invalid", "basePrice");
        PartnerRules.UnitCapacity(adults, children);

        var u = new Unit
        {
            PropertyId = propertyId,
            NameRu = PartnerRules.RequiredName(input.NameRu, "nameRu"),
            NameKy = PartnerRules.OptionalName(input.NameKy, "nameKy"),
            CapacityAdults = adults,
            CapacityChildren = children,
            BasePrice = PartnerRules.Price(price, "basePrice"),
            IsActive = input.IsActive ?? true,
        };
        db.Units.Add(u);
        await db.SaveChangesAsync(ct);
        return ToDto(u);
    }

    public async Task<PartnerUnitDto> UpdateUnitAsync(Guid userId, Guid unitId, UnitInput input, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        var u = await db.Units.FirstOrDefaultAsync(x => x.Id == unitId && x.Property!.PartnerId == pid, ct)
                ?? throw new NotFoundException();

        if (input.NameRu is not null) u.NameRu = PartnerRules.RequiredName(input.NameRu, "nameRu");
        if (input.NameKy is not null) u.NameKy = PartnerRules.OptionalName(input.NameKy, "nameKy");
        if (input.CapacityAdults is not null || input.CapacityChildren is not null)
        {
            var adults = input.CapacityAdults ?? u.CapacityAdults;
            var children = input.CapacityChildren ?? u.CapacityChildren;
            PartnerRules.UnitCapacity(adults, children);
            u.CapacityAdults = adults;
            u.CapacityChildren = children;
        }
        if (input.BasePrice is { } price) u.BasePrice = PartnerRules.Price(price, "basePrice");
        if (input.IsActive is { } active) u.IsActive = active;

        await db.SaveChangesAsync(ct);
        return ToDto(u);
    }

    // ------------------------------------------------------------------ тарифы

    public async Task<IReadOnlyList<RateDto>> ListRatesAsync(Guid userId, Guid unitId, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        await EnsureUnitAsync(pid, unitId, ct);
        return await db.Rates.AsNoTracking().Where(r => r.UnitId == unitId)
            .OrderBy(r => r.DateFrom).ThenBy(r => r.DateTo)
            .Select(r => new RateDto(r.Id, r.DateFrom, r.DateTo, r.PricePerNight, r.MinNights)).ToListAsync(ct);
    }

    /// <summary>Тарифы могут перекрываться: для даты действует тариф с самым поздним началом (правило расчёта цены).</summary>
    public async Task<RateDto> AddRateAsync(Guid userId, Guid unitId, RateInput input, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        await EnsureUnitAsync(pid, unitId, ct);

        var start = input.DateFrom ?? throw new ValidationException("rate_invalid", "dateFrom");
        var end = input.DateTo ?? throw new ValidationException("rate_invalid", "dateTo");
        PartnerRules.Rate(start, end, input.PricePerNight, input.MinNights, Clock.Today);

        var r = new Rate { UnitId = unitId, DateFrom = start, DateTo = end, PricePerNight = input.PricePerNight, MinNights = input.MinNights };
        db.Rates.Add(r);
        await db.SaveChangesAsync(ct);
        return new RateDto(r.Id, r.DateFrom, r.DateTo, r.PricePerNight, r.MinNights);
    }

    public async Task DeleteRateAsync(Guid userId, Guid rateId, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        var rows = await db.Rates
            .Where(r => r.Id == rateId && db.Units.Any(u => u.Id == r.UnitId && u.Property!.PartnerId == pid))
            .ExecuteDeleteAsync(ct);
        if (rows == 0) throw new NotFoundException();
    }

    // ------------------------------------------------------------------ закрытие дат и календарь

    public async Task<IReadOnlyList<BlockDto>> ListBlocksAsync(Guid userId, Guid unitId, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        await EnsureUnitAsync(pid, unitId, ct);
        var today = Clock.Today;
        return await db.BlockedDates.AsNoTracking().Where(b => b.UnitId == unitId && b.DateTo > today)
            .OrderBy(b => b.DateFrom)
            .Select(b => new BlockDto(b.Id, b.DateFrom, b.DateTo, b.Reason)).ToListAsync(ct);
    }

    /// <summary>Закрыть даты юнита. Нельзя закрывать даты, на которые уже есть бронь или удержание.</summary>
    public async Task<BlockDto> AddBlockAsync(Guid userId, Guid unitId, BlockInput input, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        await EnsureUnitAsync(pid, unitId, ct);

        var start = input.DateFrom ?? throw new ValidationException("block_invalid", "dateFrom");
        var end = input.DateTo ?? throw new ValidationException("block_invalid", "dateTo");
        PartnerRules.Block(start, end, Clock.Today);

        var booked = await db.BookingItems.AnyAsync(
            i => i.IsActive && i.UnitId == unitId && i.DateFrom < end && start < i.DateTo, ct);
        if (booked) throw new ConflictException("dates_booked");

        var b = new BlockedDate { UnitId = unitId, DateFrom = start, DateTo = end, Reason = PartnerRules.Reason(input.Reason) };
        db.BlockedDates.Add(b);
        await db.SaveChangesAsync(ct);
        return new BlockDto(b.Id, b.DateFrom, b.DateTo, b.Reason);
    }

    public async Task DeleteBlockAsync(Guid userId, Guid blockId, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        var rows = await db.BlockedDates
            .Where(b => b.Id == blockId && db.Units.Any(u => u.Id == b.UnitId && u.Property!.PartnerId == pid))
            .ExecuteDeleteAsync(ct);
        if (rows == 0) throw new NotFoundException();
    }

    /// <summary>Календарь занятости юнита: брони, удержания и закрытые даты за период (по умолчанию 90 дней вперёд).</summary>
    public async Task<IReadOnlyList<OccupancyDto>> OccupancyAsync(
        Guid userId, Guid unitId, DateOnly? fromDate, DateOnly? toDate, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        await EnsureUnitAsync(pid, unitId, ct);

        var start = fromDate ?? Clock.Today;
        var end = toDate ?? start.AddDays(90);
        if (end <= start || end.DayNumber - start.DayNumber > 366) throw new ValidationException("dates_invalid", "to");

        var bookings = await db.BookingItems.AsNoTracking()
            .Where(i => i.IsActive && i.UnitId == unitId && i.DateFrom < end && start < i.DateTo)
            .Join(db.Bookings, i => i.BookingId, b => b.Id,
                (i, b) => new { i.DateFrom, i.DateTo, b.Code, b.Status })
            .ToListAsync(ct);
        var blocks = await db.BlockedDates.AsNoTracking()
            .Where(b => b.UnitId == unitId && b.DateFrom < end && start < b.DateTo).ToListAsync(ct);

        var result = new List<OccupancyDto>();
        foreach (var b in bookings)
            result.Add(new OccupancyDto(b.Status == BookingStatus.PendingPayment ? "hold" : "booking",
                b.DateFrom, b.DateTo, b.Code, b.Status.ToSnake(), null));
        foreach (var b in blocks)
            result.Add(new OccupancyDto("block", b.DateFrom, b.DateTo, null, null, b.Reason));
        return result.OrderBy(o => o.DateFrom).ThenBy(o => o.DateTo).ToList();
    }

    // ------------------------------------------------------------------ услуги

    public async Task<IReadOnlyList<PartnerServiceDto>> ListServicesAsync(Guid userId, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        var rows = await db.Services.AsNoTracking().Where(s => s.PartnerId == pid)
            .OrderBy(s => s.CreatedAt).ToListAsync(ct);
        return rows.Select(x => ToDto(x)).ToList();
    }

    public async Task<PartnerServiceDto> CreateServiceAsync(Guid userId, ServiceInput input, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);

        if (!EnumExtensions.TryParseSnake<ServiceKind>(input.Kind, out var kind)) throw new ValidationException("kind_invalid", "kind");
        if (!EnumExtensions.TryParseSnake<PriceUnit>(input.PriceUnit, out var unit)) throw new ValidationException("price_unit_invalid", "priceUnit");
        var price = input.Price ?? throw new ValidationException("price_invalid", "price");

        PartnerRules.ServiceScope(input.LocationId, input.PropertyId);
        if (input.PropertyId is { } propertyId
            && !await db.Properties.AnyAsync(p => p.Id == propertyId && p.PartnerId == pid, ct))
            throw new ValidationException("service_scope_invalid", "propertyId");
        if (input.LocationId is { } locationId
            && !await db.Locations.AnyAsync(l => l.Id == locationId && l.IsPublished, ct))
            throw new ValidationException("service_scope_invalid", "locationId");

        var s = new Service
        {
            PartnerId = pid,
            LocationId = input.LocationId,
            PropertyId = input.PropertyId,
            Kind = kind,
            NameRu = PartnerRules.RequiredName(input.NameRu, "nameRu"),
            NameKy = PartnerRules.OptionalName(input.NameKy, "nameKy"),
            Price = PartnerRules.Price(price, "price", allowZero: true),
            PriceUnit = unit,
            MaxPeople = PartnerRules.MaxPeople(input.MaxPeople),
            IsActive = input.IsActive ?? true,
        };
        db.Services.Add(s);
        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    /// <summary>Изменение услуги. Привязку (локация/объект) менять нельзя; отключить услугу — isActive = false.</summary>
    public async Task<PartnerServiceDto> UpdateServiceAsync(Guid userId, Guid serviceId, ServiceInput input, CancellationToken ct)
    {
        var pid = await PartnerIdAsync(userId, ct);
        var s = await db.Services.FirstOrDefaultAsync(x => x.Id == serviceId && x.PartnerId == pid, ct)
                ?? throw new NotFoundException();

        if ((input.LocationId is { } loc && loc != s.LocationId) || (input.PropertyId is { } prop && prop != s.PropertyId))
            throw new ValidationException("service_scope_invalid", "locationId");

        if (input.Kind is not null)
        {
            if (!EnumExtensions.TryParseSnake<ServiceKind>(input.Kind, out var kind)) throw new ValidationException("kind_invalid", "kind");
            s.Kind = kind;
        }
        if (input.PriceUnit is not null)
        {
            if (!EnumExtensions.TryParseSnake<PriceUnit>(input.PriceUnit, out var unit)) throw new ValidationException("price_unit_invalid", "priceUnit");
            s.PriceUnit = unit;
        }
        if (input.NameRu is not null) s.NameRu = PartnerRules.RequiredName(input.NameRu, "nameRu");
        if (input.NameKy is not null) s.NameKy = PartnerRules.OptionalName(input.NameKy, "nameKy");
        if (input.Price is { } price) s.Price = PartnerRules.Price(price, "price", allowZero: true);
        if (input.MaxPeople is not null) s.MaxPeople = PartnerRules.MaxPeople(input.MaxPeople);
        if (input.IsActive is { } active) s.IsActive = active;

        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    private static PartnerServiceDto ToDto(Service s) => new(
        s.Id, s.Kind.ToSnake(), s.NameRu, s.NameKy, s.Price, s.PriceUnit.ToSnake(), s.MaxPeople,
        s.LocationId, s.PropertyId, s.IsActive);
}
