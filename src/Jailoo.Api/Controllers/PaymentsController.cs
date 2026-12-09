using System.Text;
using System.Text.Json;
using Jailoo.Application.Bookings;
using Jailoo.Application.Payments;
using Jailoo.Infrastructure.Payments;
using Jailoo.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Jailoo.Api.Controllers;

[ApiController]
[Route("api/v1")]
public class PaymentsController(
    PaymentService payments, IVoucherService vouchers, MockPaymentProvider mock, IHostEnvironment env) : ControllerBase
{
    /// <summary>Создать платёж по брони (pending_payment). Возвращает ссылку/QR шлюза.</summary>
    [HttpPost("bookings/{id:guid}/pay")]
    [Authorize]
    [EnableRateLimiting("bookings")]
    public async Task<IActionResult> Pay(Guid id, CancellationToken ct) =>
        Ok(await payments.CreatePaymentAsync(User.GetUserId(), id, ct));

    /// <summary>Ваучер (JSON). Доступен после оплаты.</summary>
    [HttpGet("bookings/{id:guid}/voucher")]
    [Authorize]
    public async Task<IActionResult> Voucher(Guid id, CancellationToken ct) =>
        Ok(await vouchers.GetAsync(User.GetUserId(), id, Lang.From(Request), ct));

    /// <summary>Вебхук платёжной системы. Подпись проверяется, повторные уведомления безвредны.</summary>
    [HttpPost("payments/webhook/{provider}")]
    [AllowAnonymous]
    public async Task<IActionResult> Webhook(string provider, CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        var headers = Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString());
        await payments.ProcessWebhookAsync(provider, body, headers, ct);
        return Ok();
    }

    /// <summary>
    /// Только для разработки: имитирует вебхук мок-шлюза (подписывает и отправляет в тот же обработчик).
    /// outcome: succeed | fail.
    /// </summary>
    [HttpPost("payments/mock/{providerRef}/{outcome}")]
    [AllowAnonymous]
    public async Task<IActionResult> SimulateMock(string providerRef, string outcome, CancellationToken ct)
    {
        if (!env.IsDevelopment()) return NotFound();
        var status = outcome switch { "succeed" => "succeeded", "fail" => "failed", _ => null };
        if (status is null) return BadRequest("outcome должен быть succeed или fail");

        var body = JsonSerializer.Serialize(new { providerRef, status });
        var headers = new Dictionary<string, string> { ["X-Signature"] = mock.Sign(body) };
        await payments.ProcessWebhookAsync("mock", body, headers, ct);
        return Ok(new { providerRef, status });
    }
}

[ApiController]
[Route("api/v1/admin")]
[Authorize(Roles = "admin")]
public class AdminPaymentsController(PaymentService payments) : ControllerBase
{
    /// <summary>Возврат (полный или частичный). Бронь должна быть cancelled / rejected / expired.</summary>
    [HttpPost("bookings/{id:guid}/refund")]
    public async Task<IActionResult> Refund(Guid id, [FromBody] AdminRefundRequest request, CancellationToken ct) =>
        Ok(await payments.RefundBookingAsync(id, request.Amount, User.GetUserId(), request.Reason, ct));
}
