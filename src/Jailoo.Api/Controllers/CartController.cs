using Jailoo.Application.Catalog;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Jailoo.Api.Controllers;

[ApiController]
[Route("api/v1/cart")]
public class CartController(IQuoteService quotes) : ControllerBase
{
    /// <summary>
    /// Расчёт корзины. Ничего не сохраняет; клиентским ценам сервер не доверяет.
    /// Если гость вошёл (есть токен), личные промокоды (например, за отзыв) работают и в расчёте, как при создании брони.
    /// </summary>
    [HttpPost("quote")]
    [EnableRateLimiting("quote")]
    public async Task<IActionResult> Quote([FromBody] QuoteRequest request, CancellationToken ct)
    {
        Guid? userId = User.Identity?.IsAuthenticated == true ? User.GetUserId() : null;
        return Ok(await quotes.QuoteAsync(request, Lang.From(Request), userId, ct));
    }
}
