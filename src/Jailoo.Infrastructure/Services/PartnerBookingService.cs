using Jailoo.Application.Common;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Jailoo.Infrastructure.Services;

/// <summary>
/// Подтверждение и отказ брони хозяином (из Telegram или кабинета) либо администратором за хозяина.
/// partnerId = null — действие администратора над всеми позициями брони.
/// </summary>
public class PartnerBookingService(AppDbContext db, BookingService bookings, PaymentService payments, ILogger<PartnerBookingService> log)
{
    public async Task<Guid> GetPartnerIdAsync(Guid userId, CancellationToken ct)
    {
        var id = await db.Partners.AsNoTracking().Where(p => p.ProfileId == userId).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
        return id ?? throw new NotFoundException("not_a_partner");
    }

    /// <summary>Возвращает итоговый статус брони: confirmed, если подтвердили все хозяева, иначе paid.</summary>
    public async Task<BookingStatus> ConfirmAsync(Guid bookingId, Guid? partnerId, Guid? actorUserId, CancellationToken ct)
    {
        await EnsurePendingAsync(bookingId, partnerId, ct);

        var now = DateTimeOffset.UtcNow;
        var items = db.BookingItems.Where(i => i.BookingId == bookingId && i.PartnerStatus == PartnerItemStatus.Pending);
        if (partnerId is { } pid) items = items.Where(i => i.PartnerId == pid);
        await items.ExecuteUpdateAsync(s => s
            .SetProperty(i => i.PartnerStatus, PartnerItemStatus.Confirmed)
            .SetProperty(i => i.UpdatedAt, now), ct);

        var open = await db.BookingItems.AnyAsync(i => i.BookingId == bookingId && i.PartnerStatus != PartnerItemStatus.Confirmed, ct);
        if (open) return BookingStatus.Paid;

        try
        {
            await bookings.TransitionAsync(bookingId, BookingStatus.Confirmed, actorUserId,
                new { source = partnerId is null ? "admin" : "partner", partnerId }, ct);
        }
        catch (ConflictException ce) when (ce.Code == "invalid_transition")
        {
            log.LogWarning("Бронь {BookingId} изменилась во время подтверждения", bookingId);
            throw;
        }
        return BookingStatus.Confirmed;
    }

    /// <summary>Отказ: бронь -> rejected, деньги возвращаются автоматически (при сбое возврат делает админ вручную). Возвращает итоговый статус (обычно refunded).</summary>
    public async Task<BookingStatus> RejectAsync(Guid bookingId, Guid? partnerId, Guid? actorUserId, CancellationToken ct)
    {
        await EnsurePendingAsync(bookingId, partnerId, ct);

        var now = DateTimeOffset.UtcNow;
        var items = db.BookingItems.Where(i => i.BookingId == bookingId && i.PartnerStatus == PartnerItemStatus.Pending);
        if (partnerId is { } pid) items = items.Where(i => i.PartnerId == pid);
        await items.ExecuteUpdateAsync(s => s
            .SetProperty(i => i.PartnerStatus, PartnerItemStatus.Rejected)
            .SetProperty(i => i.UpdatedAt, now), ct);

        await bookings.TransitionAsync(bookingId, BookingStatus.Rejected, actorUserId,
            new { source = partnerId is null ? "admin" : "partner", partnerId }, ct);

        try
        {
            await payments.RefundBookingAsync(bookingId, null, actorUserId, "partner_rejected", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Автовозврат по отказу брони {BookingId} не выполнен — нужен ручной возврат", bookingId);
        }

        return (await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId).Select(b => new { b.Status }).FirstAsync(ct)).Status;
    }

    private async Task EnsurePendingAsync(Guid bookingId, Guid? partnerId, CancellationToken ct)
    {
        var current = await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId)
            .Select(b => new { b.Status }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException();

        if (partnerId is { } pid && !await db.BookingItems.AnyAsync(i => i.BookingId == bookingId && i.PartnerId == pid, ct))
            throw new NotFoundException(); // чужая бронь -> 404

        if (current.Status != BookingStatus.Paid) throw new ConflictException("invalid_transition");
    }
}
