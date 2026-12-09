using System.Net;
using System.Text.Json;
using Jailoo.Application.Common;
using Jailoo.Application.Notifications;
using Jailoo.Infrastructure.Persistence;
using Jailoo.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Jailoo.Infrastructure.Telegram;

/// <summary>
/// Разбор обновлений Telegram (одинаково для вебхука и polling):
/// /start КОД — привязка партнёра; /id — показать chat id (нужен для Telegram:AdminChatId);
/// кнопки «Подтвердить»/«Отклонить» под сообщением о брони.
/// </summary>
public class TelegramUpdateHandler(
    AppDbContext db, PartnerBookingService partners, ITelegramClient tg, TelegramSettings settings,
    ILogger<TelegramUpdateHandler> log)
{
    public async Task HandleAsync(string json, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("callback_query", out var cb)) await HandleCallbackAsync(cb, ct);
        else if (root.TryGetProperty("message", out var msg)) await HandleMessageAsync(msg, ct);
    }

    // ------------------------------------------------------------------ сообщения

    private async Task HandleMessageAsync(JsonElement msg, CancellationToken ct)
    {
        if (!msg.TryGetProperty("chat", out var chat) || !chat.TryGetProperty("id", out var idEl)) return;
        var chatId = idEl.GetInt64();
        var text = msg.TryGetProperty("text", out var t) ? (t.GetString() ?? "").Trim() : "";
        if (!text.StartsWith('/')) return;

        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var command = parts[0].Split('@')[0].ToLowerInvariant();
        var arg = parts.Length > 1 ? parts[1] : "";

        switch (command)
        {
            case "/id":
                await tg.SendAsync(chatId, Texts.ChatId(chatId), null, ct);
                break;
            case "/start" when arg.Length > 0:
                await LinkAsync(chatId, arg.ToUpperInvariant(), ct);
                break;
            case "/start":
                await tg.SendAsync(chatId, Texts.Welcome("ru"), null, ct);
                break;
        }
    }

    private async Task LinkAsync(long chatId, string code, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var link = await db.TelegramLinkCodes.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Code == code && c.UsedAt == null && c.ExpiresAt > now, ct);
        if (link is null)
        {
            await tg.SendAsync(chatId, Texts.LinkFailed("ru"), null, ct);
            return;
        }

        // Код одноразовый: занимаем его атомарно.
        var used = await db.TelegramLinkCodes.Where(c => c.Id == link.Id && c.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedAt, (DateTimeOffset?)now), ct);
        if (used == 0)
        {
            await tg.SendAsync(chatId, Texts.LinkFailed("ru"), null, ct);
            return;
        }

        long? chat = chatId;
        await db.Partners.Where(p => p.Id == link.PartnerId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.TelegramChatId, chat), ct);

        var profileId = await db.Partners.AsNoTracking().Where(p => p.Id == link.PartnerId).Select(p => p.ProfileId).FirstAsync(ct);
        var lang = await LocaleAsync(profileId, ct);
        await tg.SendAsync(chatId, Texts.Linked(lang), null, ct);
        log.LogInformation("Telegram привязан к партнёру {PartnerId}", link.PartnerId);
    }

    // ------------------------------------------------------------------ кнопки

    private async Task HandleCallbackAsync(JsonElement cb, CancellationToken ct)
    {
        var cbId = cb.GetProperty("id").GetString() ?? "";
        var data = cb.TryGetProperty("data", out var d) ? d.GetString() : null;

        if (!cb.TryGetProperty("message", out var m) || !CallbackData.TryParse(data, out var action, out var bookingId))
        {
            await tg.AnswerCallbackAsync(cbId, null, ct);
            return;
        }

        var chatId = m.GetProperty("chat").GetProperty("id").GetInt64();
        var messageId = m.GetProperty("message_id").GetInt64();
        var original = m.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : "";

        var isAdminAction = action is PartnerAction.AdminConfirm or PartnerAction.AdminReject;
        Jailoo.Domain.Entities.Partner? partner = null;
        var lang = "ru";

        if (isAdminAction)
        {
            if (settings.AdminChatId is null || settings.AdminChatId != chatId)
            {
                await tg.AnswerCallbackAsync(cbId, "Нет доступа", ct);
                return;
            }
        }
        else
        {
            partner = await db.Partners.AsNoTracking().FirstOrDefaultAsync(p => p.TelegramChatId == chatId, ct);
            if (partner is null)
            {
                await tg.AnswerCallbackAsync(cbId, "Аккаунт не привязан", ct);
                return;
            }
            lang = await LocaleAsync(partner.ProfileId, ct);
        }

        string footer;
        try
        {
            switch (action)
            {
                case PartnerAction.Confirm:
                    await partners.ConfirmAsync(bookingId, partner!.Id, partner.ProfileId, ct);
                    footer = Texts.Confirmed(lang);
                    break;
                case PartnerAction.Reject:
                    await partners.RejectAsync(bookingId, partner!.Id, partner.ProfileId, ct);
                    footer = Texts.Rejected(lang);
                    break;
                case PartnerAction.AdminConfirm:
                    await partners.ConfirmAsync(bookingId, null, null, ct);
                    footer = Texts.ConfirmedByAdmin;
                    break;
                default:
                    await partners.RejectAsync(bookingId, null, null, ct);
                    footer = Texts.RejectedByAdmin;
                    break;
            }
        }
        catch (AppException ex)
        {
            await tg.AnswerCallbackAsync(cbId, Messages.Get(ex.Code, lang), ct);
            return;
        }

        await tg.AnswerCallbackAsync(cbId, "OK", ct);
        try { await tg.EditTextAsync(chatId, messageId, WebUtility.HtmlEncode(original) + "\n\n" + footer, ct); }
        catch (TelegramApiException ex) { log.LogWarning("Telegram: не удалось обновить сообщение: {Message}", ex.Message); }
    }

    private async Task<string> LocaleAsync(Guid userId, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Locale).FirstOrDefaultAsync(ct) ?? "ru";
}
