using Jailoo.Application.Admin;
using Jailoo.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jailoo.Api.Controllers;

/// <summary>Кабинет администратора (роль admin): партнёры, модерация, брони, выплаты, промокоды, отчёты.</summary>
[ApiController]
[Route("api/v1/admin")]
[Authorize(Roles = "admin")]
public class AdminCabinetController(AdminCatalogService catalog, AdminOpsService ops) : ControllerBase
{
    // ---------------------------------------------------------------- партнёры

    [HttpGet("partners")]
    public async Task<IActionResult> Partners([FromQuery] AdminPartnersQuery query, CancellationToken ct) =>
        Ok(await catalog.ListPartnersAsync(query, ct));

    /// <summary>Завести хозяина по телефону. Он входит по SMS-коду; пользователь создаётся, если его ещё нет.</summary>
    [HttpPost("partners")]
    public async Task<IActionResult> CreatePartner([FromBody] CreatePartnerInput input, CancellationToken ct) =>
        StatusCode(201, await catalog.CreatePartnerAsync(User.GetUserId(), input, ct));

    [HttpPut("partners/{id:guid}")]
    public async Task<IActionResult> UpdatePartner(Guid id, [FromBody] UpdatePartnerInput input, CancellationToken ct) =>
        Ok(await catalog.UpdatePartnerAsync(User.GetUserId(), id, input, ct));

    // ---------------------------------------------------------------- модерация объектов

    [HttpGet("properties")]
    public async Task<IActionResult> Properties([FromQuery] AdminPropertiesQuery query, CancellationToken ct) =>
        Ok(await catalog.ListPropertiesAsync(query, Lang.From(Request), ct));

    /// <summary>Опубликовать / снять с публикации, отметить «проверено».</summary>
    [HttpPost("properties/{id:guid}/moderate")]
    public async Task<IActionResult> Moderate(Guid id, [FromBody] ModerateInput input, CancellationToken ct) =>
        Ok(await catalog.ModerateAsync(User.GetUserId(), id, input, Lang.From(Request), ct));

    // ---------------------------------------------------------------- брони

    [HttpGet("bookings")]
    public async Task<IActionResult> Bookings([FromQuery] AdminBookingsQuery query, CancellationToken ct) =>
        Ok(await ops.ListBookingsAsync(query, ct));

    [HttpGet("bookings/{id:guid}")]
    public async Task<IActionResult> Booking(Guid id, CancellationToken ct) =>
        Ok(await ops.GetBookingAsync(id, Lang.From(Request), ct));

    // ---------------------------------------------------------------- выплаты

    [HttpGet("payouts")]
    public async Task<IActionResult> Payouts([FromQuery] PayoutsQuery query, CancellationToken ct) =>
        Ok(await ops.ListPayoutsAsync(query, ct));

    /// <summary>Создать выплаты по завершённым броням с полной оплатой. Повторный вызов дублей не создаёт.</summary>
    [HttpPost("payouts/generate")]
    public async Task<IActionResult> GeneratePayouts(CancellationToken ct) =>
        Ok(await ops.GeneratePayoutsAsync(User.GetUserId(), ct));

    [HttpPost("payouts/{id:guid}/status")]
    public async Task<IActionResult> SetPayoutStatus(Guid id, [FromBody] SetPayoutStatusInput input, CancellationToken ct) =>
        Ok(await ops.SetPayoutStatusAsync(User.GetUserId(), id, input, ct));

    // ---------------------------------------------------------------- промокоды

    [HttpGet("promo-codes")]
    public async Task<IActionResult> PromoCodes(CancellationToken ct) =>
        Ok(await catalog.ListPromoCodesAsync(ct));

    [HttpPost("promo-codes")]
    public async Task<IActionResult> CreatePromo([FromBody] CreatePromoInput input, CancellationToken ct) =>
        StatusCode(201, await catalog.CreatePromoCodeAsync(User.GetUserId(), input, ct));

    [HttpPost("promo-codes/{id:guid}/disable")]
    public async Task<IActionResult> DisablePromo(Guid id, CancellationToken ct) =>
        Ok(await catalog.DisablePromoCodeAsync(User.GetUserId(), id, ct));

    // ---------------------------------------------------------------- отчёты

    /// <summary>Сводка за период (по дате создания брони). По умолчанию — последние 30 дней.</summary>
    [HttpGet("reports/summary")]
    public async Task<IActionResult> Summary([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        Ok(await ops.SummaryAsync(from, to, ct));
}
