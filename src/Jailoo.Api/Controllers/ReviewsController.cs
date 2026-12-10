using Jailoo.Application.Reviews;
using Jailoo.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Jailoo.Api.Controllers;

/// <summary>Отзывы гостя и публичный список отзывов объекта.</summary>
[ApiController]
[Route("api/v1")]
public class ReviewsController(ReviewService reviews) : ControllerBase
{
    /// <summary>Оставить отзыв по завершённой брони. В ответе личный промокод −5% на следующую бронь.</summary>
    [HttpPost("bookings/{id:guid}/review")]
    [Authorize]
    [EnableRateLimiting("bookings")]
    public async Task<IActionResult> Create(Guid id, [FromBody] CreateReviewInput input, CancellationToken ct) =>
        StatusCode(201, await reviews.CreateAsync(User.GetUserId(), id, input, ct));

    /// <summary>Мой отзыв по брони (404, если ещё не оставлен).</summary>
    [HttpGet("bookings/{id:guid}/review")]
    [Authorize]
    public async Task<IActionResult> Mine(Guid id, CancellationToken ct) =>
        Ok(await reviews.GetMineAsync(User.GetUserId(), id, ct));

    /// <summary>Мои действующие личные промокоды.</summary>
    [HttpGet("me/promo-codes")]
    [Authorize]
    public async Task<IActionResult> MyPromoCodes(CancellationToken ct) =>
        Ok(await reviews.MyPromoCodesAsync(User.GetUserId(), ct));

    /// <summary>Одобренные отзывы объекта (постранично).</summary>
    [HttpGet("properties/{id:guid}/reviews")]
    public async Task<IActionResult> ForProperty(Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        Ok(await reviews.ListPublicAsync(id, page, pageSize, Lang.From(Request), ct));
}

/// <summary>Модерация отзывов (роль admin).</summary>
[ApiController]
[Route("api/v1/admin")]
[Authorize(Roles = "admin")]
public class AdminReviewsController(ReviewService reviews) : ControllerBase
{
    [HttpGet("reviews")]
    public async Task<IActionResult> List([FromQuery] AdminReviewsQuery query, CancellationToken ct) =>
        Ok(await reviews.ListAdminAsync(query, Lang.From(Request), ct));

    /// <summary>approved показывает отзыв на странице объекта, hidden скрывает.</summary>
    [HttpPost("reviews/{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, [FromBody] SetReviewStatusInput input, CancellationToken ct) =>
        Ok(await reviews.SetStatusAsync(User.GetUserId(), id, input, Lang.From(Request), ct));
}
