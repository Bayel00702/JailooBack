namespace Jailoo.Application.Auth;

public class SendOtpRequest { public string? Phone { get; set; } }

public class VerifyOtpRequest
{
    public string? Phone { get; set; }
    public string? Code { get; set; }
    /// <summary>Согласие на обработку персональных данных — обязательно при первой регистрации.</summary>
    public bool AcceptTerms { get; set; }
    public string? Name { get; set; }
}

public class RefreshRequest { public string? RefreshToken { get; set; } }

public record UserDto(Guid Id, string Phone, string Name, string Locale, IReadOnlyList<string> Roles);
public record AuthResultDto(string AccessToken, string RefreshToken, int ExpiresInSeconds, UserDto User);

public interface IAuthService
{
    Task SendOtpAsync(string? phone, CancellationToken ct);
    Task<AuthResultDto> VerifyOtpAsync(VerifyOtpRequest request, string lang, CancellationToken ct);
    Task<AuthResultDto> RefreshAsync(string? refreshToken, CancellationToken ct);
    Task LogoutAsync(string? refreshToken, CancellationToken ct);
    Task<UserDto> GetMeAsync(Guid userId, CancellationToken ct);
}

/// <summary>SMS-провайдер за интерфейсом. Сейчас — мок (пишет код в лог).</summary>
public interface ISmsSender
{
    Task SendAsync(string phone, string text, CancellationToken ct);
}
