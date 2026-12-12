using Jailoo.Domain.Common;
using System.Linq.Expressions;
using Jailoo.Application.Common;
using Jailoo.Application.Notifications;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Jailoo.Infrastructure.Notifications;

/// <summary>
/// Уведомления (запускается фоновой задачей раз в минуту, всё идемпотентно через booking_notices):
/// новая оплаченная бронь -> Telegram партнёру; через 1 час без ответа -> напоминание; через 2 часа -> админу;
/// отмена гостем -> партнёру; письма туристу (оплата, подтверждение, отказ), если у него указан email.
/// </summary>
public class NotificationService(
    AppDbContext db, ITelegramClient tg, IEmailSender email, TelegramSettings tgSettings, ILogger<NotificationService> log)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = 0;
        n += await SafeAsync("new_booking", NewBookingsAsync, ct);
        n += await SafeAsync("reminder", RemindersAsync, ct);
        n += await SafeAsync("escalation", EscalationsAsync, ct);
        n += await SafeAsync("cancelled", CancelledAsync, ct);
        n += await SafeAsync("emails", TouristEmailsAsync, ct);
        return n;
    }

    private async Task<int> SafeAsync(string stage, Func<CancellationToken, Task<int>> pass, CancellationToken ct)
    {
        try { return await pass(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Уведомления: сбой этапа {Stage}", stage);
            return 0;
        }
    }

    // ------------------------------------------------------------------ партнёрам

    private async Task<int> NewBookingsAsync(CancellationToken ct)
    {
        var pairs = await db.BookingItems.AsNoTracking()
            .Where(i => i.PartnerStatus == PartnerItemStatus.Pending
                        && db.Bookings.Any(b => b.Id == i.BookingId && b.Status == BookingStatus.Paid)
                        && !db.BookingNotices.Any(n => n.BookingId == i.BookingId && n.Kind == NoticeKinds.NewBooking && n.RecipientId == i.PartnerId))
            .Select(i => new { i.BookingId, i.PartnerId })
            .Distinct().OrderBy(x => x.BookingId).ThenBy(x => x.PartnerId).Take(50).ToListAsync(ct);

        var sent = 0;
        foreach (var p in pairs)
            if (await TryAsync(() => SendPartnerCardAsync(p.BookingId, p.PartnerId, NoticeKinds.NewBooking, ct), p.BookingId)) sent++;
        return sent;
    }

    private async Task<int> RemindersAsync(CancellationToken ct)
    {
        var cutoff = DateTimeOffset.UtcNow.AddHours(-1);
        var due = await db.BookingNotices.AsNoTracking()
            .Where(n => n.Kind == NoticeKinds.NewBooking && n.SentAt < cutoff
                        && db.Bookings.Any(b => b.Id == n.BookingId && b.Status == BookingStatus.Paid)
                        && db.BookingItems.Any(i => i.BookingId == n.BookingId && i.PartnerId == n.RecipientId && i.PartnerStatus == PartnerItemStatus.Pending)
                        && !db.BookingNotices.Any(r => r.BookingId == n.BookingId && r.RecipientId == n.RecipientId && r.Kind == NoticeKinds.Reminder1h))
            .OrderBy(n => n.SentAt).Take(50)
            .Select(n => new { n.BookingId, n.RecipientId }).ToListAsync(ct);

        var sent = 0;
        foreach (var d in due)
            if (await TryAsync(() => SendPartnerCardAsync(d.BookingId, d.RecipientId, NoticeKinds.Reminder1h, ct), d.BookingId)) sent++;
        return sent;
    }

    private async Task<int> EscalationsAsync(CancellationToken ct)
    {
        var cutoff = DateTimeOffset.UtcNow.AddHours(-2);
        var due = await db.BookingNotices.AsNoTracking()
            .Where(n => n.Kind == NoticeKinds.NewBooking && n.SentAt < cutoff
                        && db.Bookings.Any(b => b.Id == n.BookingId && b.Status == BookingStatus.Paid)
                        && db.BookingItems.Any(i => i.BookingId == n.BookingId && i.PartnerId == n.RecipientId && i.PartnerStatus == PartnerItemStatus.Pending)
                        && !db.BookingNotices.Any(r => r.BookingId == n.BookingId && r.RecipientId == n.RecipientId && r.Kind == NoticeKinds.Escalation2h))
            .OrderBy(n => n.SentAt).Take(50)
            .Select(n => new { n.BookingId, n.RecipientId }).ToListAsync(ct);

        var sent = 0;
        foreach (var d in due)
            if (await TryAsync(() => SendEscalationAsync(d.BookingId, d.RecipientId, ct), d.BookingId)) sent++;
        return sent;
    }

    private async Task<int> CancelledAsync(CancellationToken ct)
    {
        var rows = await db.BookingNotices.AsNoTracking()
            .Where(n => n.Kind == NoticeKinds.NewBooking
                        && db.Bookings.Any(b => b.Id == n.BookingId && (b.Status == BookingStatus.Cancelled || b.Status == BookingStatus.Refunded))
                        && !db.BookingItems.Any(i => i.BookingId == n.BookingId && i.PartnerStatus == PartnerItemStatus.Rejected)
                        && !db.BookingNotices.Any(c => c.BookingId == n.BookingId && c.RecipientId == n.RecipientId && c.Kind == NoticeKinds.Cancelled))
            .OrderBy(n => n.SentAt).Take(50)
            .Select(n => new { n.BookingId, n.RecipientId }).ToListAsync(ct);

        var sent = 0;
        foreach (var r in rows)
            if (await TryAsync(() => SendCancelledAsync(r.BookingId, r.RecipientId, ct), r.BookingId)) sent++;
        return sent;
    }

    /// <summary>Новая бронь или напоминание партнёру. Нет привязанного Telegram — сообщение уходит админу.</summary>
    private async Task SendPartnerCardAsync(Guid bookingId, Guid partnerId, string kind, CancellationToken ct)
    {
        var b = await db.Bookings.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == bookingId, ct);
        var partner = await db.Partners.AsNoTracking().FirstOrDefaultAsync(p => p.Id == partnerId, ct);
        if (b is null || partner is null) return;

        var lang = await LocaleAsync(partner.ProfileId, ct);
        var toAdmin = partner.TelegramChatId is null;
        var target = partner.TelegramChatId ?? tgSettings.AdminChatId;

        if (target is null && tg.IsConfigured)
        {
            log.LogWarning("Партнёр {Partner} без Telegram, а Telegram:AdminChatId не задан: бронь {Code} некому показать",
                partner.DisplayName, b.Code);
            await RecordAsync(bookingId, kind, partnerId, "telegram", null, null, ct);
            return;
        }

        string text;
        IReadOnlyList<TelegramButton> buttons;
        var reminder = kind == NoticeKinds.Reminder1h;
        if (toAdmin)
        {
            var info = await PartnerInfoAsync(b, partnerId, "ru", ct);
            text = Texts.AdminPartnerWithoutTelegram(partner.DisplayName) + Texts.PartnerNewBooking("ru", info);
            buttons = AdminButtons(bookingId);
        }
        else
        {
            var info = await PartnerInfoAsync(b, partnerId, lang, ct);
            text = reminder ? Texts.PartnerReminder(lang, info) : Texts.PartnerNewBooking(lang, info);
            buttons = PartnerButtons(lang, bookingId);
        }

        var msgId = await tg.SendAsync(target ?? 0, text, buttons, ct);
        await RecordAsync(bookingId, kind, partnerId, "telegram", target, msgId, ct);
    }

    private async Task SendEscalationAsync(Guid bookingId, Guid partnerId, CancellationToken ct)
    {
        var b = await db.Bookings.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == bookingId, ct);
        var partner = await db.Partners.AsNoTracking().FirstOrDefaultAsync(p => p.Id == partnerId, ct);
        if (b is null || partner is null) return;

        var admin = tgSettings.AdminChatId;
        if (admin is null && tg.IsConfigured)
        {
            log.LogWarning("Эскалация брони {Code}: Telegram:AdminChatId не задан", b.Code);
            await RecordAsync(bookingId, NoticeKinds.Escalation2h, partnerId, "telegram", null, null, ct);
            return;
        }

        var info = await PartnerInfoAsync(b, partnerId, "ru", ct);
        var msgId = await tg.SendAsync(admin ?? 0, Texts.AdminEscalation(info, partner.DisplayName, partner.Phone), AdminButtons(bookingId), ct);
        await RecordAsync(bookingId, NoticeKinds.Escalation2h, partnerId, "telegram", admin, msgId, ct);
    }

    private async Task SendCancelledAsync(Guid bookingId, Guid partnerId, CancellationToken ct)
    {
        var b = await db.Bookings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == bookingId, ct);
        var partner = await db.Partners.AsNoTracking().FirstOrDefaultAsync(p => p.Id == partnerId, ct);
        if (b is null || partner is null) return;

        long? chat = null;
        long? msgId = null;
        if (partner.TelegramChatId is { } pc)
        {
            var lang = await LocaleAsync(partner.ProfileId, ct);
            msgId = await tg.SendAsync(pc, Texts.PartnerCancelled(lang, b.Code, b.CheckIn, b.CheckOut), null, ct);
            chat = pc;
        }
        await RecordAsync(bookingId, NoticeKinds.Cancelled, partnerId, "telegram", chat, msgId, ct);
    }

    private static IReadOnlyList<TelegramButton> PartnerButtons(string lang, Guid bookingId) =>
    [
        new TelegramButton(Texts.BtnConfirm(lang), CallbackData.Build(PartnerAction.Confirm, bookingId)),
        new TelegramButton(Texts.BtnReject(lang), CallbackData.Build(PartnerAction.Reject, bookingId)),
    ];

    private static IReadOnlyList<TelegramButton> AdminButtons(Guid bookingId) =>
    [
        new TelegramButton(Texts.AdminBtnConfirm, CallbackData.Build(PartnerAction.AdminConfirm, bookingId)),
        new TelegramButton(Texts.AdminBtnReject, CallbackData.Build(PartnerAction.AdminReject, bookingId)),
    ];

    // ------------------------------------------------------------------ туристу (email)

    private async Task<int> TouristEmailsAsync(CancellationToken ct)
    {
        var n = 0;
        n += await EmailPassAsync(NoticeKinds.EmailPaid,
            b => b.Status == BookingStatus.Paid || b.Status == BookingStatus.Confirmed, ct);
        n += await EmailPassAsync(NoticeKinds.EmailConfirmed,
            b => b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.Completed, ct);
        n += await EmailPassAsync(NoticeKinds.EmailRejected,
            b => (b.Status == BookingStatus.Rejected || b.Status == BookingStatus.Refunded)
                 && b.Items.Any(i => i.PartnerStatus == PartnerItemStatus.Rejected), ct);
        return n;
    }

    private async Task<int> EmailPassAsync(string kind, Expression<Func<Booking, bool>> filter, CancellationToken ct)
    {
        var ids = await db.Bookings.AsNoTracking().Where(filter)
            .Where(b => db.Users.Any(u => u.Id == b.UserId && u.Email != null && u.Email != "")
                        && !db.BookingNotices.Any(n => n.BookingId == b.Id && n.Kind == kind && n.RecipientId == b.UserId))
            .OrderBy(b => b.CreatedAt).Select(b => b.Id).Take(30).ToListAsync(ct);

        var sent = 0;
        foreach (var id in ids)
            if (await TryAsync(() => SendEmailAsync(kind, id, ct), id)) sent++;
        return sent;
    }

    private async Task SendEmailAsync(string kind, Guid bookingId, CancellationToken ct)
    {
        var b = await db.Bookings.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == bookingId, ct);
        if (b is null) return;
        var user = await db.Users.AsNoTracking().Where(u => u.Id == b.UserId)
            .Select(u => new { u.Email, u.Locale }).FirstOrDefaultAsync(ct);
        if (user?.Email is not { Length: > 0 } to) return;

        var lang = string.IsNullOrEmpty(user.Locale) ? "ru" : user.Locale;
        var info = await TouristInfoAsync(b, lang, ct);
        var (subject, html) = kind switch
        {
            NoticeKinds.EmailPaid => Texts.EmailPaid(lang, info),
            NoticeKinds.EmailConfirmed => Texts.EmailConfirmed(lang, info),
            _ => Texts.EmailRejected(lang, info),
        };

        await email.SendAsync(to, subject, html, ct);
        await RecordAsync(bookingId, kind, b.UserId, "email", null, null, ct);
    }

    // ------------------------------------------------------------------ данные для текстов

    private async Task<PartnerBookingInfo> PartnerInfoAsync(Booking b, Guid partnerId, string lang, CancellationToken ct)
    {
        var mine = b.Items.Where(i => i.PartnerId == partnerId).ToList();
        var lines = await LinesAsync(mine, lang, ct);
        var total = mine.Sum(i => i.LineTotal);
        // Онлайн уходит только комиссия; остаток гость платит хозяину на месте (в режиме full — ничего).
        var onSite = b.PaymentMode == PaymentMode.Deposit ? mine.Sum(i => i.LineTotal - i.CommissionAmount) : 0;
        return new PartnerBookingInfo(b.Code, b.CheckIn, b.CheckOut, b.Adults, b.Children,
            b.ContactName, b.ContactPhone, lines, total, onSite);
    }

    private async Task<TouristBookingInfo> TouristInfoAsync(Booking b, string lang, CancellationToken ct)
    {
        var lines = await LinesAsync(b.Items, lang, ct);
        var partnerIds = b.Items.Select(i => i.PartnerId).Distinct().ToList();
        var hosts = await db.Partners.AsNoTracking().Where(p => partnerIds.Contains(p.Id))
            .Select(p => new HostContact(p.DisplayName, p.Phone)).ToListAsync(ct);
        var refunded = await db.Payments.AsNoTracking()
            .Where(p => p.BookingId == b.Id && p.RefundOfPaymentId != null && p.Status == PaymentStatus.Refunded)
            .SumAsync(p => p.Amount, ct);
        return new TouristBookingInfo(b.Code, b.CheckIn, b.CheckOut, b.Adults, b.Children, lines,
            b.Total, b.AmountDueOnline, b.Total - b.AmountDueOnline, hosts, refunded);
    }

    private async Task<IReadOnlyList<NoticeLine>> LinesAsync(IEnumerable<BookingItem> items, string lang, CancellationToken ct)
    {
        var list = items.OrderBy(i => i.Kind).ThenBy(i => i.CreatedAt).ToList();
        var unitIds = list.Where(i => i.UnitId != null).Select(i => i.UnitId!.Value).ToList();
        var serviceIds = list.Where(i => i.ServiceId != null).Select(i => i.ServiceId!.Value).ToList();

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

        return list.Select(i => new NoticeLine(NameOf(i), i.Quantity, i.DateFrom, i.DateTo, i.LineTotal,
            i.ServiceDate, i.ServiceTime?.ToString("HH:mm"), i.MeetingPoint, i.Direction?.ToSnake(), i.People)).ToList();
    }

    private async Task<string> LocaleAsync(Guid userId, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Locale).FirstOrDefaultAsync(ct) ?? "ru";

    // ------------------------------------------------------------------ журнал

    /// <summary>Фиксирует отправку. Повторная запись (гонка) нарушает уникальный индекс — это нормально.</summary>
    private async Task RecordAsync(Guid bookingId, string kind, Guid recipientId, string channel, long? chatId, long? messageId, CancellationToken ct)
    {
        db.BookingNotices.Add(new BookingNotice
        {
            BookingId = bookingId, Kind = kind, RecipientId = recipientId, Channel = channel,
            ChatId = chatId, MessageId = messageId, SentAt = DateTimeOffset.UtcNow,
        });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); }
    }

    private async Task<bool> TryAsync(Func<Task> action, Guid bookingId)
    {
        try { await action(); return true; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Не записали в журнал — повторим на следующем тике.
            log.LogWarning("Уведомление по брони {BookingId} не отправлено: {Message}", bookingId, ex.Message);
            return false;
        }
    }
}

