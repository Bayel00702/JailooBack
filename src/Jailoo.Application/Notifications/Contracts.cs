namespace Jailoo.Application.Notifications;

public record TelegramButton(string Text, string Data);

/// <summary>Настройки Telegram. Токен хранится в User Secrets / переменных окружения. Это класс, а не record: ToString не должен печатать токен.</summary>
public sealed class TelegramSettings
{
    public string? BotToken { get; init; }
    public string? BotUsername { get; init; }
    /// <summary>Секрет вебхука: Telegram присылает его в заголовке X-Telegram-Bot-Api-Secret-Token.</summary>
    public string? WebhookSecret { get; init; }
    public long? AdminChatId { get; init; }
    /// <summary>Только для локальной разработки: бот сам опрашивает Telegram (getUpdates), публичный адрес не нужен.</summary>
    public bool Polling { get; init; }
}

public sealed class EmailSettings
{
    public string? ApiKey { get; init; }
    public string From { get; init; } = "Жайлоо <onboarding@resend.dev>";
}

public interface ITelegramClient
{
    bool IsConfigured { get; }
    string? BotUsername { get; }
    /// <summary>Отправляет HTML-сообщение. Возвращает id сообщения (null, если бот не настроен).</summary>
    Task<long?> SendAsync(long chatId, string html, IReadOnlyList<TelegramButton>? buttons, CancellationToken ct);
    Task AnswerCallbackAsync(string callbackId, string? text, CancellationToken ct);
    /// <summary>Меняет текст сообщения и убирает кнопки.</summary>
    Task EditTextAsync(long chatId, long messageId, string html, CancellationToken ct);
    Task SetWebhookAsync(string url, string? secret, CancellationToken ct);
    Task DeleteWebhookAsync(CancellationToken ct);
    /// <summary>Сырой JSON массива result из ответа getUpdates.</summary>
    Task<string> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken ct);
}

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string html, CancellationToken ct);
}

public static class NoticeKinds
{
    public const string NewBooking = "new_booking";
    public const string Reminder1h = "reminder_1h";
    public const string Escalation2h = "escalation_2h";
    public const string Cancelled = "cancelled";
    public const string EmailPaid = "email_paid";
    public const string EmailConfirmed = "email_confirmed";
    public const string EmailRejected = "email_rejected";
}

public record NoticeLine(
    string Name, int Quantity, DateOnly From, DateOnly To, int LineTotal,
    DateOnly? ServiceDate = null, string? ServiceTime = null, string? MeetingPoint = null,
    string? Direction = null, int? People = null);
public record HostContact(string Name, string Phone);

public record PartnerBookingInfo(
    string Code, DateOnly CheckIn, DateOnly CheckOut, int Adults, int Children,
    string GuestName, string GuestPhone, IReadOnlyList<NoticeLine> Lines,
    int PartnerTotal, int PartnerOnSite);

public record TouristBookingInfo(
    string Code, DateOnly CheckIn, DateOnly CheckOut, int Adults, int Children,
    IReadOnlyList<NoticeLine> Lines, int Total, int PaidOnline, int PayOnSite,
    IReadOnlyList<HostContact> Hosts, int RefundedAmount);

public enum PartnerAction { Confirm, Reject, AdminConfirm, AdminReject }

/// <summary>Данные кнопок Telegram (лимит Telegram — 64 байта): "c:{guid}" = 38 символов.</summary>
public static class CallbackData
{
    public static string Build(PartnerAction action, Guid bookingId) => $"{Prefix(action)}:{bookingId:D}";

    public static bool TryParse(string? data, out PartnerAction action, out Guid bookingId)
    {
        action = default;
        bookingId = default;
        if (string.IsNullOrEmpty(data)) return false;
        var i = data.IndexOf(':');
        if (i <= 0) return false;
        var ok = data[..i] switch
        {
            "c" => (PartnerAction?)PartnerAction.Confirm,
            "r" => PartnerAction.Reject,
            "ac" => PartnerAction.AdminConfirm,
            "ar" => PartnerAction.AdminReject,
            _ => null,
        };
        if (ok is null || !Guid.TryParse(data[(i + 1)..], out bookingId)) return false;
        action = ok.Value;
        return true;
    }

    private static string Prefix(PartnerAction a) => a switch
    {
        PartnerAction.Confirm => "c",
        PartnerAction.Reject => "r",
        PartnerAction.AdminConfirm => "ac",
        _ => "ar",
    };
}
