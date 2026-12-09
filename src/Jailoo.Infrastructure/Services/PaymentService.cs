using System.Text.Json;
using Jailoo.Application.Common;
using Jailoo.Application.Payments;
using Jailoo.Domain.Common;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Jailoo.Infrastructure.Services;

/// <summary>Платежи: создание, вебхуки (идемпотентно), автовозврат, ручные возвраты, сверка.</summary>
public class PaymentService(
    AppDbContext db, BookingService bookings, IPaymentProvider provider, ILogger<PaymentService> log)
{
    // ------------------------------------------------------------ создание платежа

    public async Task<PayResultDto> CreatePaymentAsync(Guid userId, Guid bookingId, CancellationToken ct)
    {
        var b = await db.Bookings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == bookingId && x.UserId == userId, ct)
                ?? throw new NotFoundException();
        if (b.Status != BookingStatus.PendingPayment) throw new ConflictException("booking_not_payable");
        if (b.ExpiresAt is { } exp && exp <= DateTimeOffset.UtcNow) throw new ConflictException("booking_expired");

        // Предоплата 0 (скидка покрыла комиссию): провайдер не нужен, бронь считается оплаченной.
        if (b.AmountDueOnline == 0)
        {
            var free = new Payment { BookingId = b.Id, Provider = "none", Amount = 0, Status = PaymentStatus.Succeeded, RawJson = "{\"free\":true}" };
            db.Payments.Add(free);
            await db.SaveChangesAsync(ct);
            await ApplySucceededAsync(free.Id, ct);
            return new PayResultDto("none", 0, null, null, (await StatusOfAsync(b.Id, ct)).ToSnake());
        }

        // Повторный клик «Оплатить» — отдаём тот же платёж, а не создаём второй.
        var existing = await db.Payments.AsNoTracking()
            .Where(p => p.BookingId == b.Id && p.RefundOfPaymentId == null && p.Status == PaymentStatus.Pending && p.ProviderRef != null)
            .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync(ct);
        if (existing is not null)
            return new PayResultDto(existing.Provider, existing.Amount, ReadPayUrl(existing.RawJson), existing.ProviderRef, b.Status.ToSnake());

        var payment = new Payment { BookingId = b.Id, Provider = provider.Name, Amount = b.AmountDueOnline, Status = PaymentStatus.Created };
        db.Payments.Add(payment);
        await db.SaveChangesAsync(ct);

        try
        {
            var created = await provider.CreatePaymentAsync(new CreatePaymentCommand(payment.Id, b.Id, b.Code, b.AmountDueOnline), ct);
            payment.ProviderRef = created.ProviderRef;
            payment.Status = PaymentStatus.Pending;
            payment.RawJson = JsonSerializer.Serialize(new { payUrl = created.PayUrl });
            AddAudit(userId, "payment.created", b.Id, null, "pending", new { paymentId = payment.Id, payment.Amount, payment.Provider });
            await db.SaveChangesAsync(ct);
            return new PayResultDto(provider.Name, payment.Amount, created.PayUrl, created.ProviderRef, b.Status.ToSnake());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            payment.Status = PaymentStatus.Failed;
            await db.SaveChangesAsync(CancellationToken.None);
            log.LogError(ex, "Провайдер не создал платёж для брони {BookingId}", b.Id);
            throw;
        }
    }

    // ------------------------------------------------------------ вебхук

    public async Task ProcessWebhookAsync(string providerName, string body, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        if (!string.Equals(providerName, provider.Name, StringComparison.OrdinalIgnoreCase)) throw new NotFoundException();
        var ev = await provider.HandleWebhookAsync(body, headers, ct); // проверка подписи внутри
        await ApplyEventAsync(ev, ct);
    }

    /// <summary>Идемпотентно: повторное событие с тем же providerRef ничего не меняет.</summary>
    private async Task ApplyEventAsync(ProviderWebhookEvent ev, CancellationToken ct)
    {
        if (ev.Status == ProviderPaymentStatus.Pending) return;

        var payment = await db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Provider == provider.Name && p.ProviderRef == ev.ProviderRef && p.RefundOfPaymentId == null, ct)
            ?? throw new NotFoundException();
        var id = payment.Id;
        var raw = ToJson(ev.RawJson);

        if (ev.Status == ProviderPaymentStatus.Failed)
        {
            var failed = await db.Payments.Where(p => p.Id == id && (p.Status == PaymentStatus.Created || p.Status == PaymentStatus.Pending))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PaymentStatus.Failed).SetProperty(p => p.RawJson, raw), ct);
            if (failed > 0)
            {
                AddAudit(null, "payment.failed", payment.BookingId, "pending", "failed", new { paymentId = id });
                await db.SaveChangesAsync(ct);
            }
            return; // бронь остаётся pending_payment: можно попробовать оплатить снова
        }

        // Сумма из уведомления должна совпасть с суммой платежа.
        if (ev.Amount is { } amount && amount != payment.Amount)
        {
            log.LogError("Сумма вебхука {Got} не совпадает с платежом {Expected} (payment {PaymentId})", amount, payment.Amount, id);
            AddAudit(null, "payment.amount_mismatch", payment.BookingId, null, null, new { paymentId = id, expected = payment.Amount, got = amount });
            await db.SaveChangesAsync(ct);
            return;
        }

        var updated = await db.Payments
            .Where(p => p.Id == id && (p.Status == PaymentStatus.Created || p.Status == PaymentStatus.Pending || p.Status == PaymentStatus.Failed))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PaymentStatus.Succeeded).SetProperty(p => p.RawJson, raw), ct);

        // updated == 0: платёж уже succeeded (повторный вебхук). ApplySucceeded идемпотентен и на повторе ничего не меняет,
        // но заодно доводит дело до конца, если прошлая обработка оборвалась между шагами.
        if (updated == 0 && payment.Status != PaymentStatus.Succeeded) return;
        await ApplySucceededAsync(id, ct);
    }

    /// <summary>Применяет успешный платёж к брони.</summary>
    private async Task ApplySucceededAsync(Guid paymentId, CancellationToken ct)
    {
        var p = await db.Payments.AsNoTracking().FirstAsync(x => x.Id == paymentId, ct);

        // Платёж уже возвращали (автовозврат до сбоя) — не воскрешаем бронь, только дозавершаем статус.
        if (await db.Payments.AnyAsync(r => r.RefundOfPaymentId == paymentId && r.Status != PaymentStatus.Failed, ct))
        {
            await RefundCoreAsync(p.BookingId, paymentId, null, null, "finalize", ct);
            return;
        }

        var status = await StatusOfAsync(p.BookingId, ct);
        switch (status)
        {
            case BookingStatus.PendingPayment:
                try { await bookings.TransitionAsync(p.BookingId, BookingStatus.Paid, null, new { paymentId, amount = p.Amount }, ct); }
                catch (ConflictException ce) when (ce.Code == "invalid_transition")
                {
                    await ApplySucceededAsync(paymentId, ct); // статус успел измениться (например, истёк) — разбираем заново
                }
                break;

            case BookingStatus.Expired:
                // Оплата после истечения: если даты ещё свободны — бронь восстанавливается, иначе — автоматический возврат.
                try { await bookings.TransitionAsync(p.BookingId, BookingStatus.Paid, null, new { paymentId, amount = p.Amount, restored = true }, ct); }
                catch (ConflictException ce) when (ce.Code == "dates_taken")
                {
                    await RefundCoreAsync(p.BookingId, paymentId, null, null, "late_payment_dates_taken", ct);
                }
                break;

            case BookingStatus.Paid or BookingStatus.Confirmed or BookingStatus.Completed:
                if (await IsDuplicateAsync(p, ct))
                    await RefundCoreAsync(p.BookingId, paymentId, null, null, "duplicate_payment", ct);
                break;

            default: // cancelled / rejected / refunded
                await RefundCoreAsync(p.BookingId, paymentId, null, null, "booking_not_active", ct);
                break;
        }
    }

    private async Task<bool> IsDuplicateAsync(Payment p, CancellationToken ct)
    {
        var firstId = await db.Payments.AsNoTracking()
            .Where(x => x.BookingId == p.BookingId && x.RefundOfPaymentId == null && x.Status == PaymentStatus.Succeeded)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Select(x => x.Id).FirstAsync(ct);
        return firstId != p.Id;
    }

    // ------------------------------------------------------------ возвраты

    /// <summary>Ручной возврат админом (ТЗ: «возвраты вручную»). Бронь должна быть cancelled / rejected / expired.</summary>
    public async Task<RefundResultDto> RefundBookingAsync(Guid bookingId, int? amount, Guid? actorUserId, string? reason, CancellationToken ct)
    {
        var current = await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId).Select(b => new { b.Status }).FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException();
        if (current.Status is not (BookingStatus.Cancelled or BookingStatus.Rejected or BookingStatus.Expired or BookingStatus.Refunded))
            throw new ConflictException("invalid_transition");

        var refunded = await RefundCoreAsync(bookingId, null, amount, actorUserId, reason ?? "manual_refund", ct);
        return new RefundResultDto(refunded, (await StatusOfAsync(bookingId, ct)).ToSnake());
    }

    /// <summary>
    /// Возвращает деньги. onlyPaymentId — вернуть только по этому платежу (дубль, поздняя оплата), иначе по всем.
    /// Безопасно при гонках: расчёт под advisory-lock, строки возврата создаются со статусом pending ДО обращения к шлюзу.
    /// </summary>
    private async Task<int> RefundCoreAsync(Guid bookingId, Guid? onlyPaymentId, int? amount, Guid? actor, string reason, CancellationToken ct)
    {
        var planned = new List<(Guid RowId, int Take, string ProviderRef)>();

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({bookingId.ToString()}))", ct);

            var paid = await db.Payments.AsNoTracking()
                .Where(p => p.BookingId == bookingId && p.RefundOfPaymentId == null && p.Status == PaymentStatus.Succeeded)
                .OrderBy(p => p.CreatedAt).ToListAsync(ct);
            var refunds = await db.Payments.AsNoTracking()
                .Where(p => p.BookingId == bookingId && p.RefundOfPaymentId != null
                            && (p.Status == PaymentStatus.Refunded || p.Status == PaymentStatus.Pending))
                .ToListAsync(ct);

            var scope = onlyPaymentId is { } only ? paid.Where(p => p.Id == only).ToList() : paid;
            var refundable = scope.Sum(p => p.Amount - refunds.Where(r => r.RefundOfPaymentId == p.Id).Sum(r => r.Amount));

            if (amount is { } a && (a <= 0 || a > refundable)) throw new ValidationException("refund_exceeds", "amount");
            var remaining = amount ?? refundable;

            foreach (var p in scope)
            {
                if (remaining <= 0) break;
                var left = p.Amount - refunds.Where(r => r.RefundOfPaymentId == p.Id).Sum(r => r.Amount);
                var take = Math.Min(left, remaining);
                if (take <= 0 || p.ProviderRef is null) continue;

                var row = new Payment
                {
                    BookingId = bookingId, Provider = p.Provider, Amount = take,
                    Status = PaymentStatus.Pending, RefundOfPaymentId = p.Id
                };
                db.Payments.Add(row);
                planned.Add((row.Id, take, p.ProviderRef));
                remaining -= take;
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        var total = 0;
        var failed = false;
        foreach (var (rowId, take, providerRef) in planned)
        {
            try
            {
                var r = await provider.RefundAsync(providerRef, take, ct);
                var refundRef = r.RefundRef;
                await db.Payments.Where(x => x.Id == rowId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, PaymentStatus.Refunded).SetProperty(x => x.ProviderRef, refundRef), ct);
                total += take;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed = true;
                log.LogError(ex, "Возврат {RowId} на {Amount} не выполнен", rowId, take);
                await db.Payments.Where(x => x.Id == rowId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, PaymentStatus.Failed), CancellationToken.None);
            }
        }

        if (total > 0)
        {
            AddAudit(actor, "payment.refunded", bookingId, null, null, new { amount = total, reason, onlyPaymentId });
            await db.SaveChangesAsync(ct);
        }

        // Если вернули всё, что было оплачено, бронь переходит в refunded.
        var allPaid = await db.Payments.Where(p => p.BookingId == bookingId && p.RefundOfPaymentId == null && p.Status == PaymentStatus.Succeeded).SumAsync(p => p.Amount, ct);
        var allRefunded = await db.Payments.Where(p => p.BookingId == bookingId && p.RefundOfPaymentId != null && p.Status == PaymentStatus.Refunded).SumAsync(p => p.Amount, ct);
        if (allPaid > 0 && allRefunded >= allPaid)
        {
            var status = await StatusOfAsync(bookingId, ct);
            if (status is BookingStatus.Cancelled or BookingStatus.Rejected or BookingStatus.Expired)
            {
                try { await bookings.TransitionAsync(bookingId, BookingStatus.Refunded, actor, new { reason }, ct); }
                catch (ConflictException) { /* уже изменили параллельно */ }
            }
        }

        if (failed) throw new ConflictException("refund_failed");
        return total;
    }

    // ------------------------------------------------------------ сверка (фоновая задача, раз в 10 минут)

    public async Task<int> ReconcileAsync(CancellationToken ct)
    {
        var fixedCount = 0;

        // 1. Платежи, зависшие в pending дольше 15 минут: спрашиваем шлюз.
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-15);
        var stale = await db.Payments.AsNoTracking()
            .Where(p => p.Status == PaymentStatus.Pending && p.RefundOfPaymentId == null && p.ProviderRef != null && p.CreatedAt < cutoff)
            .OrderBy(p => p.CreatedAt).Take(100).ToListAsync(ct);
        foreach (var p in stale)
        {
            try
            {
                var st = await provider.GetStatusAsync(p.ProviderRef!, ct);
                if (st == ProviderPaymentStatus.Pending) continue;
                await ApplyEventAsync(new ProviderWebhookEvent(p.ProviderRef!, st, null, "{\"source\":\"reconcile\"}"), ct);
                fixedCount++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Сверка платежа {PaymentId} не удалась", p.Id); }
        }

        // 2. Оплаченные платежи, у которых бронь так и осталась pending_payment/expired (обработка оборвалась).
        var orphans = await db.Payments.AsNoTracking()
            .Where(p => p.RefundOfPaymentId == null && p.Status == PaymentStatus.Succeeded
                        && db.Bookings.Any(b => b.Id == p.BookingId
                                                && (b.Status == BookingStatus.PendingPayment || b.Status == BookingStatus.Expired)))
            .OrderBy(p => p.CreatedAt).Take(100).Select(p => p.Id).ToListAsync(ct);
        foreach (var id in orphans)
        {
            try { await ApplySucceededAsync(id, ct); fixedCount++; }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Дозавершение платежа {PaymentId} не удалось", id); }
        }

        return fixedCount;
    }

    // ------------------------------------------------------------ вспомогательное

    private async Task<BookingStatus> StatusOfAsync(Guid bookingId, CancellationToken ct) =>
        (await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId).Select(b => new { b.Status }).FirstAsync(ct)).Status;

    private void AddAudit(Guid? actor, string action, Guid bookingId, string? from, string? to, object? data) =>
        db.AuditLogs.Add(new AuditLog
        {
            ActorUserId = actor, Action = action, EntityType = "booking", EntityId = bookingId,
            FromValue = from, ToValue = to, DataJson = data is null ? null : JsonSerializer.Serialize(data)
        });

    private static string ToJson(string raw)
    {
        try { using var _ = JsonDocument.Parse(raw); return raw; }
        catch (JsonException) { return JsonSerializer.Serialize(new { raw }); }
    }

    private static string? ReadPayUrl(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            return doc.RootElement.TryGetProperty("payUrl", out var u) ? u.GetString() : null;
        }
        catch (JsonException) { return null; }
    }
}
