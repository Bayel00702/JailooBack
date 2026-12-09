using System.Net.Http.Headers;
using System.Net.Http.Json;
using Jailoo.Application.Notifications;
using Microsoft.Extensions.Logging;

namespace Jailoo.Infrastructure.Notifications;

/// <summary>Письма через Resend (https://resend.com). Без ключа — только лог в консоль (режим разработки).</summary>
public sealed class ResendEmailSender(EmailSettings settings, ILogger<ResendEmailSender> log) : IEmailSender
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public async Task SendAsync(string to, string subject, string html, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            log.LogInformation("[MOCK EMAIL] to {To}: {Subject}", to, subject);
            return;
        }

        var payload = new Dictionary<string, object>
        {
            ["from"] = settings.From,
            ["to"] = new[] { to },
            ["subject"] = subject,
            ["html"] = html,
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
        {
            Content = JsonContent.Create(payload),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);

        using var resp = await Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Resend вернул {(int)resp.StatusCode}");
    }
}
