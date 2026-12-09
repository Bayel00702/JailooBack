using Jailoo.Application.Catalog;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Jailoo.Api.Controllers;

[ApiController]
[Route("api/v1/cart")]
public class CartController(IQuoteService quotes) : ControllerBase
{
    /// <summary>Расчёт корзины. Ничего не сохраняет; клиентским ценам сервер не доверяет.</summary>
    [HttpPost("quote")]
    [EnableRateLimiting("quote")]
    public async Task<IActionResult> Quote([FromBody] QuoteRequest request, CancellationToken ct) =>
        // userId появится вместе с авторизацией (этап 3); до тех пор персональные промокоды недоступны.
        Ok(await quotes.QuoteAsync(request, Lang.From(Request), userId: null, ct));
}
