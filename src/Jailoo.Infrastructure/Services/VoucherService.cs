using Jailoo.Application.Bookings;
using Jailoo.Application.Common;
using Jailoo.Domain.Common;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

/// <summary>Ваучер (JSON). PDF и письмо — следующий шаг этапа 4.</summary>
public class VoucherService(AppDbContext db) : IVoucherService
{
    public async Task<VoucherDto> GetAsync(Guid userId, Guid bookingId, string lang, CancellationToken ct)
    {
        var b = await db.Bookings.AsNoTracking().Include(x => x.Items)
                    .FirstOrDefaultAsync(x => x.Id == bookingId && x.UserId == userId, ct)
                ?? throw new NotFoundException();
        if (b.Status is not (BookingStatus.Paid or BookingStatus.Confirmed or BookingStatus.Completed))
            throw new ConflictException("voucher_unavailable");

        var unitIds = b.Items.Where(i => i.UnitId != null).Select(i => i.UnitId!.Value).ToList();
        var serviceIds = b.Items.Where(i => i.ServiceId != null).Select(i => i.ServiceId!.Value).ToList();
        var partnerIds = b.Items.Select(i => i.PartnerId).Distinct().ToList();

        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id))
            .Select(u => new
            {
                u.Id, u.NameRu, u.NameKy,
                PropNameRu = u.Property!.NameRu, PropNameKy = u.Property!.NameKy,
                CancellationDays = u.Property!.CancellationDays,
                LocNameRu = u.Property!.Location!.NameRu, LocNameKy = u.Property!.Location!.NameKy,
                Lat = u.Property!.Location!.Lat, Lng = u.Property!.Location!.Lng,
                HowRu = u.Property!.Location!.HowToGetRu, HowKy = u.Property!.Location!.HowToGetKy,
                NotesRu = u.Property!.Location!.ImportantNotesRu, NotesKy = u.Property!.Location!.ImportantNotesKy
            }).ToListAsync(ct);
        var unitMap = units.ToDictionary(u => u.Id);

        var svcMap = await db.Services.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var partners = await db.Partners.AsNoTracking().Where(p => partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        string NameOf(BookingItem i)
        {
            if (i.UnitId is { } uid && unitMap.TryGetValue(uid, out var u))
                return $"{L.Pick(lang, u.PropNameRu, u.PropNameKy)} — {L.Pick(lang, u.NameRu, u.NameKy)}";
            if (i.ServiceId is { } sid && svcMap.TryGetValue(sid, out var s)) return L.Pick(lang, s.NameRu, s.NameKy);
            return "";
        }

        var items = b.Items.OrderBy(i => i.Kind).ThenBy(i => i.CreatedAt)
            .Select(i => new VoucherItemDto(NameOf(i), i.DateFrom, i.DateTo, i.Quantity)).ToList();

        // Остаток на месте по каждому партнёру (режим deposit): его строки минус наша комиссия.
        var partnerRows = b.Items.GroupBy(i => i.PartnerId).Select(g =>
        {
            var p = partners.GetValueOrDefault(g.Key);
            var onSite = b.PaymentMode == PaymentMode.Deposit ? g.Sum(i => i.LineTotal - i.CommissionAmount) : 0;
            return new VoucherPartnerDto(p?.DisplayName ?? "", p?.Phone ?? "", onSite);
        }).ToList();

        var first = units.FirstOrDefault();
        var place = first is null ? null : new VoucherPlaceDto(
            L.Pick(lang, first.LocNameRu, first.LocNameKy), first.Lat, first.Lng,
            L.Pick(lang, first.HowRu, first.HowKy), L.Pick(lang, first.NotesRu, first.NotesKy));

        return new VoucherDto(b.Code, b.Status.ToSnake(), b.CheckIn, b.CheckOut,
            b.CheckOut.DayNumber - b.CheckIn.DayNumber, b.Adults, b.Children, b.ContactName, b.ContactPhone,
            items, partnerRows, place, units.Count == 0 ? 7 : units.Max(u => u.CancellationDays),
            b.AmountDueOnline, b.Total - b.AmountDueOnline);
    }
}
