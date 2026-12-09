using System.Security.Cryptography;
using System.Text;
using Jailoo.Application.Common;
using Jailoo.Application.Notifications;
using Jailoo.Domain.Common;
using Jailoo.Infrastructure.Services;
using Jailoo.Infrastructure.Telegram;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jailoo.Api.Controllers;

public class SetWebhookRequest
{
    /// <summary>Публичный https-адрес API, например https://api.example.com/api/v1/telegram/webhook</summary>
    public string? Url { get; set; }
}

public class SetEmailRequest
{
    public string? Email { get; set; }
}

/// <summary>Вебхук Telegram. Защищён секретом в заголовке X-Telegram-Bot-Api-Secret-Token.</summary>
[ApiController]
[Route("api/v1/telegram")]
public class TelegramWebhookController(
    TelegramUpdateHandler handler, TelegramSettings settings, IHostEnvironment env, ILogger<TelegramWebhookController> log)
    : ControllerBase
{
    [HttpPost("webhook")]
    [AllowAnonymous]
    public async Task<IActionResult> Webhook(CancellationToken ct)
    {
        var expected = settings.WebhookSecret;
        if (string.IsNullOrEmpty(expected))
        {
            if (!env.IsDevelopment()) return NotFound(); // без секрета вебхук в продакшене не принимаем
        }
        else
        {
            var got = Encoding.UTF8.GetBytes(Request.Headers["X-Telegram-Bot-Api-Secret-Token"].ToString());
            var want = Encoding.UTF8.GetBytes(expected);
            if (got.Length != want.Length || !CryptographicOperations.FixedTimeEquals(got, want)) return Unauthorized();
        }

        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        try { await handler.HandleAsync(body, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Telegram: ошибка обработки вебхука"); // отвечаем 200, иначе Telegram будет повторять
        }
        return Ok();
    }
}

/// <summary>Действия хозяина: привязка Telegram, подтверждение и отказ (то же, что кнопки в боте).</summary>
[ApiController]
[Route("api/v1/partner")]
[Authorize(Roles = "partner")]
public class PartnerActionsController(PartnerBookingService partners, TelegramLinkService links) : ControllerBase
{
    /// <summary>Одноразовая ссылка t.me/бот?start=КОД: партнёр открывает её в Telegram и нажимает Start.</summary>
    [HttpPost("telegram-link")]
    public async Task<IActionResult> TelegramLink(CancellationToken ct)
    {
        var partnerId = await partners.GetPartnerIdAsync(User.GetUserId(), ct);
        return Ok(await links.CreateAsync(partnerId, ct));
    }

    [HttpPost("bookings/{id:guid}/confirm")]
    public async Task<IActionResult> Confirm(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var partnerId = await partners.GetPartnerIdAsync(userId, ct);
        var status = await partners.ConfirmAsync(id, partnerId, userId, ct);
        return Ok(new { status = status.ToSnake() });
    }

    [HttpPost("bookings/{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var partnerId = await partners.GetPartnerIdAsync(userId, ct);
        var status = await partners.RejectAsync(id, partnerId, userId, ct);
        return Ok(new { status = status.ToSnake() });
    }
}

/// <summary>Админ: привязка Telegram за партнёра, вебхук бота, подтверждение/отказ за хозяина.</summary>
[ApiController]
[Route("api/v1/admin")]
[Authorize(Roles = "admin")]
public class AdminNotificationsController(
    PartnerBookingService partners, TelegramLinkService links, ITelegramClient tg, TelegramSettings settings) : ControllerBase
{
    [HttpPost("partners/{partnerId:guid}/telegram-link")]
    public async Task<IActionResult> TelegramLink(Guid partnerId, CancellationToken ct) =>
        Ok(await links.CreateAsync(partnerId, ct));

    /// <summary>Регистрирует вебхук бота (для продакшена). Локально используйте Telegram:Polling = true.</summary>
    [HttpPost("telegram/webhook")]
    public async Task<IActionResult> SetWebhook([FromBody] SetWebhookRequest request, CancellationToken ct)
    {
        if (!tg.IsConfigured) throw new ConflictException("telegram_not_configured");
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new ValidationException("webhook_url_invalid", "url");
        await tg.SetWebhookAsync(uri.ToString(), settings.WebhookSecret, ct);
        return Ok(new { webhook = uri.ToString() });
    }

    [HttpPost("bookings/{id:guid}/confirm")]
    public async Task<IActionResult> Confirm(Guid id, CancellationToken ct) =>
        Ok(new { status = (await partners.ConfirmAsync(id, null, User.GetUserId(), ct)).ToSnake() });

    [HttpPost("bookings/{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, CancellationToken ct) =>
        Ok(new { status = (await partners.RejectAsync(id, null, User.GetUserId(), ct)).ToSnake() });
}

/// <summary>Email туриста (для писем с подтверждением).</summary>
[ApiController]
[Route("api/v1/me/email")]
[Authorize]
public class MeEmailController(ProfileService profile) : ControllerBase
{
    [HttpPut]
    public async Task<IActionResult> Set([FromBody] SetEmailRequest request, CancellationToken ct)
    {
        await profile.SetEmailAsync(User.GetUserId(), request.Email, ct);
        return NoContent();
    }
}
