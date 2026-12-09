using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jailoo.Application.Common;
using Jailoo.Application.Payments;

namespace Jailoo.Infrastructure.Payments;

/// <summary>
/// Мок платёжного шлюза для разработки и демо. Вебхук подписывается HMAC-SHA256 (заголовок X-Signature),
/// как это делают настоящие шлюзы. Формат тела: {"providerRef":"...","status":"succeeded|failed","amount":1798}.
/// </summary>
public class MockPaymentProvider(string secret) : IPaymentProvider
{
    public string Name => "mock";

    public Task<ProviderPayment> CreatePaymentAsync(CreatePaymentCommand command, CancellationToken ct)
    {
        var providerRef = "mock_" + Guid.NewGuid().ToString("N");
        return Task.FromResult(new ProviderPayment(providerRef, $"mock://pay/{providerRef}"));
    }

    public string Sign(string body) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

    public Task<ProviderWebhookEvent> HandleWebhookAsync(string body, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        var signature = headers.FirstOrDefault(h => string.Equals(h.Key, "X-Signature", StringComparison.OrdinalIgnoreCase)).Value ?? "";
        var valid = CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Sign(body)), Encoding.ASCII.GetBytes(signature.ToLowerInvariant()));
        if (!valid) throw new UnauthorizedException("webhook_signature");

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var providerRef = root.GetProperty("providerRef").GetString() ?? throw new FormatException();
            var status = root.GetProperty("status").GetString() switch
            {
                "succeeded" => ProviderPaymentStatus.Succeeded,
                "failed" => ProviderPaymentStatus.Failed,
                _ => ProviderPaymentStatus.Pending
            };
            int? amount = root.TryGetProperty("amount", out var a) && a.ValueKind == JsonValueKind.Number ? a.GetInt32() : null;
            return Task.FromResult(new ProviderWebhookEvent(providerRef, status, amount, body));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new ValidationException("webhook_invalid");
        }
    }

    public Task<ProviderRefund> RefundAsync(string providerRef, int amount, CancellationToken ct) =>
        Task.FromResult(new ProviderRefund("mockrefund_" + Guid.NewGuid().ToString("N")));

    /// <summary>У мока нет собственного хранилища: пока вебхук не пришёл, платёж считается ожидающим.</summary>
    public Task<ProviderPaymentStatus> GetStatusAsync(string providerRef, CancellationToken ct) =>
        Task.FromResult(ProviderPaymentStatus.Pending);
}
