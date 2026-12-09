namespace Jailoo.Application.Payments;

public enum ProviderPaymentStatus { Pending, Succeeded, Failed }

public record CreatePaymentCommand(Guid PaymentId, Guid BookingId, string BookingCode, int Amount);
public record ProviderPayment(string ProviderRef, string PayUrl);
public record ProviderWebhookEvent(string ProviderRef, ProviderPaymentStatus Status, int? Amount, string RawJson);
public record ProviderRefund(string RefundRef);

/// <summary>Платёжный шлюз за интерфейсом (ТЗ, раздел 10). Сейчас — MockPaymentProvider.</summary>
public interface IPaymentProvider
{
    string Name { get; }
    Task<ProviderPayment> CreatePaymentAsync(CreatePaymentCommand command, CancellationToken ct);
    /// <summary>Проверяет подпись (иначе UnauthorizedException) и разбирает уведомление.</summary>
    Task<ProviderWebhookEvent> HandleWebhookAsync(string body, IReadOnlyDictionary<string, string> headers, CancellationToken ct);
    Task<ProviderRefund> RefundAsync(string providerRef, int amount, CancellationToken ct);
    /// <summary>Для сверки, если вебхук потерялся.</summary>
    Task<ProviderPaymentStatus> GetStatusAsync(string providerRef, CancellationToken ct);
}

public record PayResultDto(string Provider, int Amount, string? PayUrl, string? ProviderRef, string BookingStatus);

public class AdminRefundRequest
{
    /// <summary>Сумма возврата, сом. Не указана — вернуть всё, что осталось.</summary>
    public int? Amount { get; set; }
    public string? Reason { get; set; }
}

public record RefundResultDto(int RefundedAmount, string BookingStatus);
