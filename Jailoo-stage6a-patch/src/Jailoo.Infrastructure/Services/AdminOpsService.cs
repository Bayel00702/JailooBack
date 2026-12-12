using System.Text.Json;
using Jailoo.Application.Admin;
using Jailoo.Application.Cabinet;
using Jailoo.Application.Common;
using Jailoo.Domain.Common;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

/// <summary>Админ: брони (поиск, детали, платежи, журнал), выплаты хозяевам, отчёты.</summary>
public class AdminOpsService(AppDbContext db)
{
    // ------------------------------------------------------------------ брони

    public async Task<PagedResult<AdminBookingListItemDto>> ListBookingsAsync(AdminBookingsQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);

        var query = db.Bookings.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            if (!EnumExtensions.TryParseSnake<BookingStatus>(q.Status, out var status))
                throw new ValidationException("status_invalid", "status");
            query = query.Where(b => b.Status == status);
        }
        if (q.From is { } fromDate) query = query.Where(b => b.CheckIn >= fromDate);
        if (q.To is { } toDate) query = query.Where(b => b.CheckIn <= toDate);
        if (q.PartnerId is { } partnerId) query = query.Where(b => b.Items.Any(i => i.PartnerId == partnerId));
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var like = AdminRules.LikePattern(q.Q);
            query = query.Where(b => EF.Functions.ILike(b.Code, like) || EF.Functions.ILike(b.ContactPhone, like)
                                     || EF.Functions.ILike(b.ContactName, like));
        }

        var total = await query.CountAsync(ct);
        var rows = await query.Include(b => b.Items)
            .OrderByDescending(b => b.CreatedAt).ThenBy(b => b.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);

        var partnerIds = rows.SelectMany(b => b.Items.Select(i => i.PartnerId)).Distinct().ToList();
        var names = await db.Partners.AsNoTracking().Where(p => partnerIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.DisplayName, ct);

        var items = rows.Select(b => new AdminBookingListItemDto(
            b.Id, b.Code, b.Status.ToSnake(), b.CheckIn, b.CheckOut, b.ContactName, b.ContactPhone,
            b.Total, b.AmountDueOnline, b.PaymentMode.ToSnake(),
            b.Items.Select(i => i.PartnerId).Distinct().Select(id => names.GetValueOrDefault(id, "")).ToList(),
            b.CreatedAt)).ToList();
        return new PagedResult<AdminBookingListItemDto>(items, total, page, size);
    }

    public async Task<AdminBookingDetailDto> GetBookingAsync(Guid bookingId, string lang, CancellationToken ct)
    {
        var b = await db.Bookings.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == bookingId, ct)
                ?? throw new NotFoundException();

        var partnerIds = b.Items.Select(i => i.PartnerId).Distinct().ToList();
        var partnerNames = await db.Partners.AsNoTracking().Where(p => partnerIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.DisplayName, ct);

        var unitIds = b.Items.Where(i => i.UnitId != null).Select(i => i.UnitId!.Value).ToList();
        var serviceIds = b.Items.Where(i => i.ServiceId != null).Select(i => i.ServiceId!.Value).ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id))
            .Select(u => new { u.Id, u.NameRu, u.NameKy, PropRu = u.Property!.NameRu, PropKy = u.Property!.NameKy })
            .ToListAsync(ct);
        var services = await db.Services.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToListAsync(ct);

        string NameOf(BookingItem i)
        {
            if (i.UnitId is { } uid && units.FirstOrDefault(x => x.Id == uid) is { } unit)
                return $"{L.Pick(lang, unit.PropRu, unit.PropKy)} — {L.Pick(lang, unit.NameRu, unit.NameKy)}";
            if (i.ServiceId is { } sid && services.FirstOrDefault(x => x.Id == sid) is { } svc)
                return L.Pick(lang, svc.NameRu, svc.NameKy);
            return "";
        }

        var items = b.Items.OrderBy(i => i.Kind).ThenBy(i => i.CreatedAt).Select(i => new AdminBookingItemDto(
            i.Kind.ToSnake(), NameOf(i), partnerNames.GetValueOrDefault(i.PartnerId, ""), i.DateFrom, i.DateTo,
            i.Quantity, i.LineTotal, i.CommissionAmount, i.PartnerStatus.ToSnake(),
            i.ServiceDate, i.ServiceTime?.ToString("HH:mm"), i.MeetingPoint, i.Direction?.ToSnake(), i.People)).ToList();

        var payments = await db.Payments.AsNoTracking().Where(p => p.BookingId == bookingId)
            .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).ToListAsync(ct);
        var audit = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == "booking" && a.EntityId == bookingId)
            .OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id).Take(100).ToListAsync(ct);

        return new AdminBookingDetailDto(
            b.Id, b.Code, b.Status.ToSnake(), b.UserId, b.CheckIn, b.CheckOut, b.Adults, b.Children,
            b.ContactName, b.ContactPhone, b.Subtotal, b.Discount, b.Total, b.CommissionTotal, b.AmountDueOnline,
            b.PaymentMode.ToSnake(), b.ExpiresAt, b.CreatedAt, items,
            payments.Select(p => new AdminPaymentDto(p.Id, p.Provider, p.Amount, p.Status.ToSnake(), p.ProviderRef,
                p.RefundOfPaymentId != null, p.CreatedAt)).ToList(),
            audit.Select(a => new AdminAuditDto(a.Action, a.FromValue, a.ToValue, a.ActorUserId, a.DataJson, a.CreatedAt)).ToList());
    }

    // ------------------------------------------------------------------ выплаты

    public async Task<PagedResult<PayoutDto>> ListPayoutsAsync(PayoutsQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);

        var query = db.Payouts.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            if (!EnumExtensions.TryParseSnake<PayoutStatus>(q.Status, out var status))
                throw new ValidationException("payout_status_invalid", "status");
            query = query.Where(p => p.Status == status);
        }
        if (q.PartnerId is { } partnerId) query = query.Where(p => p.PartnerId == partnerId);

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
            .Skip((page - 1) * size).Take(size)
            .Select(p => new
            {
                p.Id, p.PartnerId,
                PartnerName = db.Partners.Where(x => x.Id == p.PartnerId).Select(x => x.DisplayName).FirstOrDefault(),
                p.BookingId,
                Code = db.Bookings.Where(x => x.Id == p.BookingId).Select(x => x.Code).FirstOrDefault(),
                p.Amount, p.Status, p.SentAt, p.CreatedAt,
            }).ToListAsync(ct);

        var items = rows.Select(r => new PayoutDto(r.Id, r.PartnerId, r.PartnerName ?? "", r.BookingId, r.Code ?? "",
            r.Amount, r.Status.ToSnake(), r.SentAt, r.CreatedAt)).ToList();
        return new PagedResult<PayoutDto>(items, total, page, size);
    }

    /// <summary>
    /// Создаёт выплаты по завершённым броням с полной онлайн-оплатой (по одной на хозяина и бронь).
    /// Повторный вызов ничего не дублирует: под advisory-lock и с проверкой уже созданных выплат.
    /// </summary>
    public async Task<GeneratePayoutsResult> GeneratePayoutsAsync(Guid actorId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({7001001})", ct);

        var rows = await db.BookingItems.AsNoTracking()
            .Where(i => i.Booking!.Status == BookingStatus.Completed && i.Booking.PaymentMode == PaymentMode.Full
                        && !db.Payouts.Any(po => po.BookingId == i.BookingId && po.PartnerId == i.PartnerId))
            .OrderBy(i => i.BookingId)
            .Select(i => new { i.BookingId, i.PartnerId, i.LineTotal, i.CommissionAmount })
            .Take(2000).ToListAsync(ct);

        var created = 0;
        var sum = 0;
        foreach (var g in rows.GroupBy(r => (r.BookingId, r.PartnerId)))
        {
            var amount = AdminRules.PayoutAmount(g.Select(r => (r.LineTotal, r.CommissionAmount)));
            if (amount <= 0) continue;

            var payout = new Payout { PartnerId = g.Key.PartnerId, BookingId = g.Key.BookingId, Amount = amount };
            db.Payouts.Add(payout);
            db.AuditLogs.Add(new AuditLog
            {
                ActorUserId = actorId, Action = "payout.created", EntityType = "payout", EntityId = payout.Id,
                ToValue = PayoutStatus.Planned.ToSnake(),
                DataJson = JsonSerializer.Serialize(new { payout.BookingId, payout.PartnerId, amount }),
            });
            created++;
            sum += amount;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new GeneratePayoutsResult(created, sum);
    }

    /// <summary>planned -> sent / failed; failed -> planned / sent. Отправленная выплата (sent) не меняется.</summary>
    public async Task<PayoutDto> SetPayoutStatusAsync(Guid actorId, Guid payoutId, SetPayoutStatusInput input, CancellationToken ct)
    {
        if (!EnumExtensions.TryParseSnake<PayoutStatus>(input.Status, out var to))
            throw new ValidationException("payout_status_invalid", "status");

        var p = await db.Payouts.FirstOrDefaultAsync(x => x.Id == payoutId, ct) ?? throw new NotFoundException();
        var from = p.Status;
        if (!AdminRules.CanTransitionPayout(from, to)) throw new ConflictException("invalid_transition");

        p.Status = to;
        p.SentAt = to == PayoutStatus.Sent ? DateTimeOffset.UtcNow : null;
        db.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actorId, Action = "payout.status_changed", EntityType = "payout", EntityId = p.Id,
            FromValue = from.ToSnake(), ToValue = to.ToSnake(),
            DataJson = JsonSerializer.Serialize(new { p.BookingId, p.PartnerId, p.Amount }),
        });
        await db.SaveChangesAsync(ct);

        var partnerName = await db.Partners.AsNoTracking().Where(x => x.Id == p.PartnerId).Select(x => x.DisplayName).FirstOrDefaultAsync(ct);
        var code = await db.Bookings.AsNoTracking().Where(x => x.Id == p.BookingId).Select(x => x.Code).FirstOrDefaultAsync(ct);
        return new PayoutDto(p.Id, p.PartnerId, partnerName ?? "", p.BookingId, code ?? "", p.Amount,
            p.Status.ToSnake(), p.SentAt, p.CreatedAt);
    }

    // ------------------------------------------------------------------ отчёты

    public async Task<SummaryReportDto> SummaryAsync(DateOnly? fromDate, DateOnly? toDate, CancellationToken ct)
    {
        var (start, end) = AdminRules.ReportPeriod(fromDate, toDate, Clock.Today);
        var from = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var until = new DateTimeOffset(end.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); // конец включительно

        var bookings = db.Bookings.AsNoTracking().Where(b => b.CreatedAt >= from && b.CreatedAt < until);

        var byStatus = await bookings.GroupBy(b => b.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), Total = g.Sum(x => x.Total) }).ToListAsync(ct);
        var statusRows = byStatus.OrderBy(s => s.Status).Select(s => new StatusCountDto(s.Status.ToSnake(), s.Count, s.Total)).ToList();
        var gross = byStatus.Where(s => IsActive(s.Status)).Sum(s => s.Total);

        var commission = await bookings.Where(b => b.Status == BookingStatus.Paid || b.Status == BookingStatus.Confirmed
                                                   || b.Status == BookingStatus.Completed)
            .SumAsync(b => b.CommissionTotal, ct);
        var discounts = await bookings.Where(b => b.Status == BookingStatus.Paid || b.Status == BookingStatus.Confirmed
                                                  || b.Status == BookingStatus.Completed)
            .SumAsync(b => b.Discount, ct);

        var collected = await db.Payments.AsNoTracking()
            .Where(p => p.RefundOfPaymentId == null && p.Status == PaymentStatus.Succeeded && p.CreatedAt >= from && p.CreatedAt < until)
            .SumAsync(p => p.Amount, ct);
        var refunded = await db.Payments.AsNoTracking()
            .Where(p => p.RefundOfPaymentId != null && p.Status == PaymentStatus.Refunded && p.CreatedAt >= from && p.CreatedAt < until)
            .SumAsync(p => p.Amount, ct);

        var planned = await db.Payouts.AsNoTracking()
            .Where(p => p.Status == PayoutStatus.Planned && p.CreatedAt >= from && p.CreatedAt < until).SumAsync(p => p.Amount, ct);
        var sent = await db.Payouts.AsNoTracking()
            .Where(p => p.Status == PayoutStatus.Sent && p.CreatedAt >= from && p.CreatedAt < until).SumAsync(p => p.Amount, ct);

        var top = await db.BookingItems.AsNoTracking()
            .Where(i => i.CreatedAt >= from && i.CreatedAt < until
                        && (i.Booking!.Status == BookingStatus.Paid || i.Booking.Status == BookingStatus.Confirmed
                            || i.Booking.Status == BookingStatus.Completed))
            .GroupBy(i => i.PartnerId)
            .Select(g => new
            {
                PartnerId = g.Key,
                Bookings = g.Select(x => x.BookingId).Distinct().Count(),
                Gross = g.Sum(x => x.LineTotal),
                Commission = g.Sum(x => x.CommissionAmount),
            })
            .OrderByDescending(x => x.Gross).Take(10).ToListAsync(ct);

        var ids = top.Select(t => t.PartnerId).ToList();
        var names = await db.Partners.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.DisplayName, ct);
        var topRows = top.Select(t => new TopPartnerDto(t.PartnerId, names.GetValueOrDefault(t.PartnerId, ""),
            t.Bookings, t.Gross, t.Commission)).ToList();

        return new SummaryReportDto(start, end, statusRows, gross, commission, discounts, collected, refunded, planned, sent, topRows);
    }

    private static bool IsActive(BookingStatus s) =>
        s is BookingStatus.Paid or BookingStatus.Confirmed or BookingStatus.Completed;
}
