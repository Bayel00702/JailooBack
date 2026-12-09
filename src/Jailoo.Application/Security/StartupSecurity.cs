namespace Jailoo.Application.Security;

public record StartupSecurityInput(
    bool IsDevelopment,
    string? PaymentsProvider,
    string? PaymentsMockSecret,
    string? SmsProvider,
    bool AllowMockProviders,
    string? TelegramBotToken,
    string? TelegramWebhookSecret,
    bool TelegramPolling,
    string? AllowedHosts,
    IReadOnlyList<string> CorsOrigins);

/// <summary>Errors останавливают запуск вне разработки, Warnings только пишутся в лог.</summary>
public record StartupSecurityResult(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

/// <summary>
/// Проверка настроек при старте: в продакшене приложение не должно запускаться с заглушками и слабыми секретами.
/// Чистая функция, без обращения к конфигурации: проверяется тестами.
/// </summary>
public static class StartupSecurity
{
    public const int MinSecretLength = 32;

    public static StartupSecurityResult Evaluate(StartupSecurityInput i)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        if (i.IsDevelopment) return new StartupSecurityResult(errors, warnings);

        var smsMock = IsMock(i.SmsProvider);
        var payMock = IsMock(i.PaymentsProvider);

        if (smsMock && !i.AllowMockProviders)
            errors.Add("Sms:Provider = mock запрещён вне разработки: код входа попадает в лог. " +
                       "Подключите SMS-провайдера или явно задайте Security:AllowMockProviders=true (только стенд без реальных пользователей).");
        if (payMock && !i.AllowMockProviders)
            errors.Add("Payments:Provider = mock запрещён вне разработки: оплату можно подделать. " +
                       "Подключите платёжный шлюз или явно задайте Security:AllowMockProviders=true (только стенд).");
        if (payMock && (string.IsNullOrWhiteSpace(i.PaymentsMockSecret) || i.PaymentsMockSecret.Length < MinSecretLength))
            errors.Add($"Payments:Mock:Secret не задан или короче {MinSecretLength} символов: подпись вебхука можно подделать.");

        if (!string.IsNullOrWhiteSpace(i.TelegramBotToken) && !i.TelegramPolling && string.IsNullOrWhiteSpace(i.TelegramWebhookSecret))
            errors.Add("Telegram:BotToken задан, но Telegram:WebhookSecret пуст: вебхук нельзя защитить.");

        if (i.AllowMockProviders && (smsMock || payMock))
            warnings.Add("Включён Security:AllowMockProviders: используются заглушки SMS или оплаты. Не для реальных пользователей.");
        if (string.IsNullOrWhiteSpace(i.AllowedHosts) || i.AllowedHosts.Trim() == "*")
            warnings.Add("AllowedHosts = *: укажите ваш домен API (переменная окружения AllowedHosts).");
        if (i.CorsOrigins.Count == 0 || i.CorsOrigins.Any(o => o.Contains("localhost", StringComparison.OrdinalIgnoreCase)
                                                               || o.Contains("127.0.0.1", StringComparison.Ordinal)))
            warnings.Add("Cors:Origins пуст или содержит localhost: укажите боевой домен фронта.");

        return new StartupSecurityResult(errors, warnings);
    }

    private static bool IsMock(string? provider) =>
        string.IsNullOrWhiteSpace(provider) || provider.Trim().Equals("mock", StringComparison.OrdinalIgnoreCase);
}
