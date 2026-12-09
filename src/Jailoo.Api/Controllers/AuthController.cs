using Jailoo.Application.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Jailoo.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
[EnableRateLimiting("auth")]
public class AuthController(IAuthService auth) : ControllerBase
{
    /// <summary>Отправить SMS-код (лимит: 3 в 10 минут на номер). Сейчас SMS — мок: код пишется в консоль API.</summary>
    [HttpPost("otp/send")]
    public async Task<IActionResult> Send([FromBody] SendOtpRequest request, CancellationToken ct)
    {
        await auth.SendOtpAsync(request.Phone, ct);
        return NoContent();
    }

    /// <summary>Проверить код и получить JWT. При первом входе нужно acceptTerms=true.</summary>
    [HttpPost("otp/verify")]
    public async Task<IActionResult> Verify([FromBody] VerifyOtpRequest request, CancellationToken ct) =>
        Ok(await auth.VerifyOtpAsync(request, Lang.From(Request), ct));

    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh([FromBody] RefreshRequest request, CancellationToken ct) =>
        Ok(await auth.RefreshAsync(request.RefreshToken, ct));

    /// <summary>Выход: отзывает refresh-токен.</summary>
    [HttpPost("logout")]
    public async Task<IActionResult> Logout([FromBody] RefreshRequest request, CancellationToken ct)
    {
        await auth.LogoutAsync(request.RefreshToken, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/v1/me")]
[Authorize]
public class MeController(IAuthService auth) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct) =>
        Ok(await auth.GetMeAsync(User.GetUserId(), ct));
}
