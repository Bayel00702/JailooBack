using Jailoo.Application.Cabinet;
using Jailoo.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jailoo.Api.Controllers;

/// <summary>Кабинет хозяина (роль partner): свои брони, объекты, юниты, тарифы, закрытие дат, услуги.</summary>
[ApiController]
[Route("api/v1/partner")]
[Authorize(Roles = "partner")]
public class PartnerCabinetController(PartnerCabinetService cabinet) : ControllerBase
{
    // ---------------------------------------------------------------- профиль и брони

    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct) =>
        Ok(await cabinet.GetProfileAsync(User.GetUserId(), ct));

    /// <summary>Брони с моими позициями. Неоплаченные удержания не показываются; контакты гостя — только для действующих броней.</summary>
    [HttpGet("bookings")]
    public async Task<IActionResult> Bookings([FromQuery] PartnerBookingsQuery query, CancellationToken ct) =>
        Ok(await cabinet.ListBookingsAsync(User.GetUserId(), query, ct));

    [HttpGet("bookings/{id:guid}")]
    public async Task<IActionResult> Booking(Guid id, CancellationToken ct) =>
        Ok(await cabinet.GetBookingAsync(User.GetUserId(), id, Lang.From(Request), ct));

    // ---------------------------------------------------------------- объекты и юниты

    [HttpGet("properties")]
    public async Task<IActionResult> Properties(CancellationToken ct) =>
        Ok(await cabinet.ListPropertiesAsync(User.GetUserId(), Lang.From(Request), ct));

    /// <summary>Новый объект. В каталоге появится после проверки администратором.</summary>
    [HttpPost("properties")]
    public async Task<IActionResult> CreateProperty([FromBody] PropertyInput input, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created,
            await cabinet.CreatePropertyAsync(User.GetUserId(), input, Lang.From(Request), ct));

    [HttpPut("properties/{id:guid}")]
    public async Task<IActionResult> UpdateProperty(Guid id, [FromBody] PropertyInput input, CancellationToken ct) =>
        Ok(await cabinet.UpdatePropertyAsync(User.GetUserId(), id, input, Lang.From(Request), ct));

    [HttpPost("properties/{id:guid}/units")]
    public async Task<IActionResult> CreateUnit(Guid id, [FromBody] UnitInput input, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await cabinet.CreateUnitAsync(User.GetUserId(), id, input, ct));

    [HttpPut("units/{id:guid}")]
    public async Task<IActionResult> UpdateUnit(Guid id, [FromBody] UnitInput input, CancellationToken ct) =>
        Ok(await cabinet.UpdateUnitAsync(User.GetUserId(), id, input, ct));

    // ---------------------------------------------------------------- тарифы

    [HttpGet("units/{id:guid}/rates")]
    public async Task<IActionResult> Rates(Guid id, CancellationToken ct) =>
        Ok(await cabinet.ListRatesAsync(User.GetUserId(), id, ct));

    [HttpPost("units/{id:guid}/rates")]
    public async Task<IActionResult> AddRate(Guid id, [FromBody] RateInput input, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await cabinet.AddRateAsync(User.GetUserId(), id, input, ct));

    [HttpDelete("rates/{rateId:guid}")]
    public async Task<IActionResult> DeleteRate(Guid rateId, CancellationToken ct)
    {
        await cabinet.DeleteRateAsync(User.GetUserId(), rateId, ct);
        return NoContent();
    }

    // ---------------------------------------------------------------- закрытие дат и календарь

    [HttpGet("units/{id:guid}/blocks")]
    public async Task<IActionResult> Blocks(Guid id, CancellationToken ct) =>
        Ok(await cabinet.ListBlocksAsync(User.GetUserId(), id, ct));

    [HttpPost("units/{id:guid}/blocks")]
    public async Task<IActionResult> AddBlock(Guid id, [FromBody] BlockInput input, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await cabinet.AddBlockAsync(User.GetUserId(), id, input, ct));

    [HttpDelete("blocks/{blockId:guid}")]
    public async Task<IActionResult> DeleteBlock(Guid blockId, CancellationToken ct)
    {
        await cabinet.DeleteBlockAsync(User.GetUserId(), blockId, ct);
        return NoContent();
    }

    /// <summary>Календарь занятости: брони, удержания и закрытые даты. from/to по умолчанию: сегодня и +90 дней.</summary>
    [HttpGet("units/{id:guid}/occupancy")]
    public async Task<IActionResult> Occupancy(
        Guid id, [FromQuery(Name = "from")] DateOnly? fromDate, [FromQuery(Name = "to")] DateOnly? toDate, CancellationToken ct) =>
        Ok(await cabinet.OccupancyAsync(User.GetUserId(), id, fromDate, toDate, ct));

    // ---------------------------------------------------------------- услуги

    [HttpGet("services")]
    public async Task<IActionResult> Services(CancellationToken ct) =>
        Ok(await cabinet.ListServicesAsync(User.GetUserId(), ct));

    [HttpPost("services")]
    public async Task<IActionResult> CreateService([FromBody] ServiceInput input, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await cabinet.CreateServiceAsync(User.GetUserId(), input, ct));

    [HttpPut("services/{id:guid}")]
    public async Task<IActionResult> UpdateService(Guid id, [FromBody] ServiceInput input, CancellationToken ct) =>
        Ok(await cabinet.UpdateServiceAsync(User.GetUserId(), id, input, ct));
}
