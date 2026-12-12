using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Jailoo.Application.Bookings;
using Jailoo.Application.Common;
using Jailoo.Domain.Common;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Jailoo.Infrastructure.Services;

public class BookingService(AppDbContext db, QuoteService quotes, ILogger<BookingService> log) : IBookingService
{
    public const int HoldMinutes = 15;

    // ---------------------------------------------------------------- создание

    public async Task<BookingDetailDto> CreateAsync(Guid userId, CreateBookingRequest req, string lang, CancellationToken ct)
    {
        var contactName = (req.ContactName ?? "").Trim();
        if (contactName.Length is < 2 or > 100) throw new ValidationException("contact_invalid", "contactName");
        if (!PhoneNormalizer.TryNormalize(req.ContactPhone, out var contactPhone))
            throw new ValidationException("phone_invalid", "contactPhone");

        // Пересчёт на сервере: клиентским ценам не доверяем.
        var c = await quotes.ComputeAsync(req, userId, ct);
        var q = c.Pricing;
        var now = DateTimeOffset.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (c.PromoCodeId is { } promoId)
            {
                // Атомарно занимаем использование промокода; при откате транзакции оно вернётся.
                var used = await db.PromoCodes.Where(p => p.Id == promoId && p.UsedCount < p.MaxUses)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.UsedCount, p => p.UsedCount + 1), ct);
                if (used == 0) throw new ValidationException("promo_invalid", "promoCode");
            }

            var booking = new Booking
            {
                Code = await NewUniqueCodeAsync(c.Stay.From, ct),
                UserId = userId,
                Status = BookingStatus.PendingPayment,
                CheckIn = c.Stay.From,
                CheckOut = c.Stay.To,
                Adults = req.Adults,
                Children = req.Children,
                ContactName = contactName,
                ContactPhone = contactPhone,
                Subtotal = q.Subtotal,
                Discount = q.Discount,
                Total = q.Total,
                CommissionTotal = q.CommissionTotal,
                AmountDueOnline = q.AmountDueOnline,
                PaymentMode = c.Mode,
                PromoCodeId = c.PromoCodeId,
                ExpiresAt = now.AddMinutes(HoldMinutes),
            };

            // Цены «замораживаются» в строках брони.
            foreach (var l in q.Lines)
            {
                booking.Items.Add(new BookingItem
                {
                    Kind = l.Kind, UnitId = l.UnitId, ServiceId = l.ServiceId, PartnerId = l.PartnerId,
                    DateFrom = l.DateFrom, DateTo = l.DateTo, Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice, LineTotal = l.LineTotal,
                    CommissionRateBp = l.CommissionRateBp, CommissionAmount = l.CommissionAmount,
                    ServiceDate = l.Details?.Date, ServiceTime = l.Details?.Time,
                    MeetingPoint = l.Details?.MeetingPoint, Direction = l.Details?.Direction,
                    People = l.Details?.People,
                });
            }

            db.Bookings.Add(booking);
            AddAudit(userId, "booking.created", booking.Id, null, BookingStatus.PendingPayment.ToSnake(),
                new { booking.Code, booking.Total, booking.AmountDueOnline });

            await db.SaveChangesAsync(ct);   // exclusion constraint сработает здесь, если даты заняли параллельно
            await tx.CommitAsync(ct);

            return await GetAsync(userId, booking.Id, lang, ct);
        }
        catch (DbUpdateException ex) when (IsExclusionViolation(ex))
        {
            throw new ConflictException("dates_taken");
        }
    }

    // ---------------------------------------------------------------- чтение

    public async Task<IReadOnlyList<BookingListItemDto>> ListAsync(Guid userId, CancellationToken ct)
    {
        var rows = await db.Bookings.AsNoTracking()
            .Where(b => b.UserId == userId).OrderByDescending(b => b.CreatedAt).ToListAsync(ct);
        return rows.Select(b => new BookingListItemDto(b.Id, b.Code, b.Status.ToSnake(), b.CheckIn, b.CheckOut,
            b.Total, b.AmountDueOnline, b.ExpiresAt, b.CreatedAt)).ToList();
    }

    public async Task<BookingDetailDto> GetAsync(Guid userId, Guid bookingId, string lang, CancellationToken ct)
    {
        // Чужая бронь -> 404 (а не 403), чтобы нельзя было перебирать id.
        var b = await db.Bookings.AsNoTracking().Include(x => x.Items)
                    .FirstOrDefaultAsync(x => x.Id == bookingId && x.UserId == userId, ct)
                ?? throw new NotFoundException();

        var unitIds = b.Items.Where(i => i.UnitId != null).Select(i => i.UnitId!.Value).ToList();
        var serviceIds = b.Items.Where(i => i.ServiceId != null).Select(i => i.ServiceId!.Value).ToList();

        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id))
            .Select(u => new
            {
                u.Id, u.NameRu, u.NameKy,
                PropNameRu = u.Property!.NameRu, PropNameKy = u.Property!.NameKy,
                CancellationDays = u.Property!.CancellationDays
            }).ToListAsync(ct);
        var unitMap = units.ToDictionary(u => u.Id);

        var svcMap = await db.Services.AsNoTracking().Where(s => serviceIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);

        string NameOf(BookingItem i)
        {
            if (i.UnitId is { } uid && unitMap.TryGetValue(uid, out var u))
                return $"{L.Pick(lang, u.PropNameRu, u.PropNameKy)} — {L.Pick(lang, u.NameRu, u.NameKy)}";
            if (i.ServiceId is { } sid && svcMap.TryGetValue(sid, out var s))
                return L.Pick(lang, s.NameRu, s.NameKy);
            return "";
        }

        var items = b.Items.OrderBy(i => i.Kind).ThenBy(i => i.CreatedAt).Select(i => new BookingItemDto(
            i.Kind.ToSnake(), NameOf(i), i.DateFrom, i.DateTo, i.Quantity, i.UnitPrice, i.LineTotal,
            i.PartnerStatus.ToSnake(), i.ServiceDate, i.ServiceTime?.ToString("HH:mm"), i.MeetingPoint,
            i.Direction?.ToSnake(), i.People)).ToList();

        // Контакты хозяев — только после оплаты.
        IReadOnlyList<PartnerContactDto>? contacts = null;
        if (b.Status is BookingStatus.Paid or BookingStatus.Confirmed or BookingStatus.Completed)
        {
            var pids = b.Items.Select(i => i.PartnerId).Distinct().ToList();
            contacts = await db.Partners.AsNoTracking().Where(p => pids.Contains(p.Id))
                .Select(p => new PartnerContactDto(p.DisplayName, p.Phone)).ToListAsync(ct);
        }

        var cancelDays = units.Count == 0 ? 7 : units.Max(u => u.CancellationDays);
        int? refundNow = b.Status is BookingStatus.Paid or BookingStatus.Confirmed
            ? CancellationPolicy.Refund(b.AmountDueOnline, b.CheckIn, Clock.Today, cancelDays) : null;

        return new BookingDetailDto(b.Id, b.Code, b.Status.ToSnake(), b.CheckIn, b.CheckOut, b.Adults, b.Children,
            b.ContactName, b.ContactPhone, b.Subtotal, b.Discount, b.Total, b.CommissionTotal,
            b.AmountDueOnline, b.Total - b.AmountDueOnline, b.PaymentMode.ToSnake(), b.ExpiresAt, b.CreatedAt,
            cancelDays, refundNow, items, contacts);
    }

    // ---------------------------------------------------------------- отмена

    public async Task<CancelResultDto> CancelAsync(Guid userId, Guid bookingId, CancellationToken ct)
    {
        var b = await db.Bookings.AsNoTracking().Include(x => x.Items)
                    .FirstOrDefaultAsync(x => x.Id == bookingId && x.UserId == userId, ct)
                ?? throw new NotFoundException();

        BookingStateMachine.Ensure(b.Status, BookingStatus.Cancelled);
        var today = Clock.Today;
        if (b.CheckIn < today) throw new ConflictException("booking_not_cancellable");

        var refund = 0;
        if (b.Status is BookingStatus.Paid or BookingStatus.Confirmed)
        {
            var unitIds = b.Items.Where(i => i.UnitId != null).Select(i => i.UnitId!.Value).ToList();
            var days = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id))
                .Select(u => u.Property!.CancellationDays).ToListAsync(ct);
            refund = CancellationPolicy.Refund(b.AmountDueOnline, b.CheckIn, today, days.Count == 0 ? 7 : days.Max());
        }

        // Сам возврат денег появится на этапе 4 (платежи); пока сумма фиксируется в журнале аудита.
        await TransitionAsync(b.Id, BookingStatus.Cancelled, userId, new { refundAmount = refund }, ct);
        return new CancelResultDto(BookingStatus.Cancelled.ToSnake(), refund);
    }

    // ---------------------------------------------------------------- переходы статусов (ядро)

    /// <summary>
    /// Единственное место, где меняется статус брони. Проверяет машину статусов, атомарно (UPDATE ... WHERE status = from)
    /// меняет статус, освобождает/занимает даты (is_active), возвращает промокод при истечении и пишет аудит.
    /// </summary>
    public async Task TransitionAsync(Guid bookingId, BookingStatus to, Guid? actorUserId, object? data, CancellationToken ct)
    {
        var current = await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId)
            .Select(b => new { b.Status, b.PromoCodeId }).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException();

        var from = current.Status;
        BookingStateMachine.Ensure(from, to);
        var holds = to.HoldsDates();
        var now = DateTimeOffset.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var rows = await db.Bookings.Where(b => b.Id == bookingId && b.Status == from)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, to).SetProperty(b => b.UpdatedAt, now), ct);
            if (rows == 0) throw new ConflictException("invalid_transition"); // кто-то успел изменить статус раньше

            await db.BookingItems.Where(i => i.BookingId == bookingId)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.IsActive, holds).SetProperty(i => i.UpdatedAt, now), ct);

            var releasePromo = to == BookingStatus.Expired || (to == BookingStatus.Cancelled && from == BookingStatus.PendingPayment);
            if (releasePromo && current.PromoCodeId is { } promoId)
            {
                await db.PromoCodes.Where(p => p.Id == promoId && p.UsedCount > 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.UsedCount, p => p.UsedCount - 1), ct);
            }

            AddAudit(actorUserId, "booking.status_changed", bookingId, from.ToSnake(), to.ToSnake(), data);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ExclusionViolation)
        {
            // Например, восстановление просроченной брони, а даты уже заняты.
            throw new ConflictException("dates_taken");
        }
        catch (DbUpdateException ex) when (IsExclusionViolation(ex))
        {
            throw new ConflictException("dates_taken");
        }
    }

    // ---------------------------------------------------------------- фоновые задачи

    /// <summary>Просроченные удержания (pending_payment, expires_at в прошлом) -> expired, даты освобождаются.</summary>
    public async Task<int> ExpireOverdueAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var ids = await db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.PendingPayment && b.ExpiresAt < now)
            .OrderBy(b => b.CreatedAt).Select(b => b.Id).Take(200).ToListAsync(ct);

        var done = 0;
        foreach (var id in ids)
        {
            try { await TransitionAsync(id, BookingStatus.Expired, null, new { reason = "hold_expired" }, ct); done++; }
            catch (ConflictException) { /* успели оплатить или отменить — пропускаем */ }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Не удалось истечь бронь {BookingId}", id); }
        }
        return done;
    }

    /// <summary>Подтверждённые брони после даты выезда -> completed.</summary>
    public async Task<int> CompleteFinishedAsync(CancellationToken ct)
    {
        var today = Clock.Today;
        var ids = await db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.Confirmed && b.CheckOut < today)
            .OrderBy(b => b.CreatedAt).Select(b => b.Id).Take(200).ToListAsync(ct);

        var done = 0;
        foreach (var id in ids)
        {
            try { await TransitionAsync(id, BookingStatus.Completed, null, new { reason = "stay_finished" }, ct); done++; }
            catch (ConflictException) { }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Не удалось завершить бронь {BookingId}", id); }
        }
        return done;
    }

    // ---------------------------------------------------------------- вспомогательное

    private void AddAudit(Guid? actor, string action, Guid entityId, string? from, string? to, object? data) =>
        db.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actor, Action = action, EntityType = "booking", EntityId = entityId,
            FromValue = from, ToValue = to, DataJson = data is null ? null : JsonSerializer.Serialize(data)
        });

    private static bool IsExclusionViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation };

    /// <summary>Читаемый по телефону код: JL-27-0612-7KQ4 (год и день заезда + 4 символа без похожих 0/O/1/I).</summary>
    private async Task<string> NewUniqueCodeAsync(DateOnly checkIn, CancellationToken ct)
    {
        const string alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        var prefix = $"JL-{checkIn.ToString("yy", CultureInfo.InvariantCulture)}-{checkIn.ToString("MMdd", CultureInfo.InvariantCulture)}-";
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var suffix = new char[4];
            for (var i = 0; i < suffix.Length; i++) suffix[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
            var code = prefix + new string(suffix);
            if (!await db.Bookings.AnyAsync(b => b.Code == code, ct)) return code;
        }
        throw new InvalidOperationException("Не удалось сгенерировать уникальный код брони");
    }
}
