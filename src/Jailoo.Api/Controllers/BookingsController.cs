using Jailoo.Application.Bookings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Jailoo.Api.Controllers;

[ApiController]
[Route("api/v1/bookings")]
[Authorize]
public class BookingsController(IBookingService bookings) : ControllerBase
{
    /// <summary>Создать бронь из корзины: pending_payment, даты удерживаются 15 минут. 409, если даты заняли.</summary>
    [HttpPost]
    [EnableRateLimiting("bookings")]
    public async Task<IActionResult> Create([FromBody] CreateBookingRequest request, CancellationToken ct)
    {
        var dto = await bookings.CreateAsync(User.GetUserId(), request, Lang.From(Request), ct);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) =>
        Ok(await bookings.ListAsync(User.GetUserId(), ct));

    /// <summary>Детали брони. Контакты хозяев приходят только после оплаты.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        Ok(await bookings.GetAsync(User.GetUserId(), id, Lang.From(Request), ct));

    /// <summary>Отмена по правилам объекта; в ответе — сумма возврата онлайн-оплаты.</summary>
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) =>
        Ok(await bookings.CancelAsync(User.GetUserId(), id, ct));
}
