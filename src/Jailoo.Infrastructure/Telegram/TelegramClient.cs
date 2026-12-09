using System.Net.Http.Json;
using System.Text.Json;
using Jailoo.Application.Notifications;
using Microsoft.Extensions.Logging;

namespace Jailoo.Infrastructure.Telegram;

/// <summary>Ошибка Telegram Bot API. Сообщение не содержит URL (в нём токен бота).</summary>
public class TelegramApiException(string method, int httpStatus, string? description)
    : Exception($"Telegram {method}: {httpStatus} {description}")
{
    public int HttpStatus { get; } = httpStatus;
}

/// <summary>Минимальный клиент Bot API поверх HttpClient (без сторонних пакетов).</summary>
public sealed class TelegramClient(TelegramSettings settings, ILogger<TelegramClient> log) : ITelegramClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public bool IsConfigured => !string.IsNullOrWhiteSpace(settings.BotToken);
    public string? BotUsername => settings.BotUsername;

    public async Task<long?> SendAsync(long chatId, string html, IReadOnlyList<TelegramButton>? buttons, CancellationToken ct)
    {
        if (!IsConfigured)
        {
            log.LogInformation("[MOCK TELEGRAM] chat {Chat}:\n{Text}", chatId, html);
            return null;
        }

        var p = new Dictionary<string, object?>
        {
            ["chat_id"] = chatId,
            ["text"] = html,
            ["parse_mode"] = "HTML",
            ["disable_web_page_preview"] = true,
        };
        if (buttons is { Count: > 0 })
        {
            var row = buttons.Select(b => new Dictionary<string, string> { ["text"] = b.Text, ["callback_data"] = b.Data }).ToList();
            p["reply_markup"] = new Dictionary<string, object> { ["inline_keyboard"] = new[] { row } };
        }

        using var doc = await CallAsync("sendMessage", p, ct);
        return doc.RootElement.GetProperty("result").GetProperty("message_id").GetInt64();
    }

    public async Task AnswerCallbackAsync(string callbackId, string? text, CancellationToken ct)
    {
        if (!IsConfigured) return;
        var p = new Dictionary<string, object?> { ["callback_query_id"] = callbackId, ["text"] = text };
        using var _ = await CallAsync("answerCallbackQuery", p, ct);
    }

    public async Task EditTextAsync(long chatId, long messageId, string html, CancellationToken ct)
    {
        if (!IsConfigured) return;
        var p = new Dictionary<string, object?>
        {
            ["chat_id"] = chatId, ["message_id"] = messageId, ["text"] = html,
            ["parse_mode"] = "HTML", ["disable_web_page_preview"] = true,
        };
        using var _ = await CallAsync("editMessageText", p, ct);
    }

    public async Task SetWebhookAsync(string url, string? secret, CancellationToken ct)
    {
        if (!IsConfigured) throw new InvalidOperationException("Telegram-бот не настроен");
        var p = new Dictionary<string, object?>
        {
            ["url"] = url,
            ["allowed_updates"] = new[] { "message", "callback_query" },
        };
        if (!string.IsNullOrWhiteSpace(secret)) p["secret_token"] = secret;
        using var _ = await CallAsync("setWebhook", p, ct);
    }

    public async Task DeleteWebhookAsync(CancellationToken ct)
    {
        if (!IsConfigured) return;
        using var _ = await CallAsync("deleteWebhook", new Dictionary<string, object?>(), ct);
    }

    public async Task<string> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken ct)
    {
        var p = new Dictionary<string, object?>
        {
            ["offset"] = offset,
            ["timeout"] = timeoutSeconds,
            ["allowed_updates"] = new[] { "message", "callback_query" },
        };
        using var doc = await CallAsync("getUpdates", p, ct);
        return doc.RootElement.GetProperty("result").GetRawText();
    }

    private async Task<JsonDocument> CallAsync(string method, object payload, CancellationToken ct)
    {
        try
        {
            using var resp = await Http.PostAsJsonAsync($"https://api.telegram.org/bot{settings.BotToken}/{method}", payload, ct);
            var text = await resp.Content.ReadAsStringAsync(ct);
            var doc = JsonDocument.Parse(text);
            if (!doc.RootElement.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
            {
                var desc = doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() : null;
                doc.Dispose();
                throw new TelegramApiException(method, (int)resp.StatusCode, desc);
            }
            return doc;
        }
        catch (HttpRequestException) { throw new TelegramApiException(method, 0, "network error"); }
        catch (JsonException) { throw new TelegramApiException(method, 0, "bad response"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new TelegramApiException(method, 0, "timeout"); }
    }
}
