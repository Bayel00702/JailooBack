using System.Security.Cryptography;
using System.Text;
using Jailoo.Application.Auth;
using Jailoo.Application.Common;
using Jailoo.Domain.Entities;
using Jailoo.Infrastructure.Identity;
using Jailoo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

public class AuthService(
    AppDbContext db, UserManager<ApplicationUser> users, TokenService tokens, ISmsSender sms) : IAuthService
{
    private const int OtpMinutes = 5;
    private const int OtpMaxAttempts = 5;
    private const int OtpSendLimit = 3;     // на номер
    private const int OtpSendWindowMin = 10; // за 10 минут
    private const int OtpGlobalPerHour = 500;  // всего по системе: защита от массовой рассылки SMS на чужие номера

    public async Task SendOtpAsync(string? phoneInput, CancellationToken ct)
    {
        if (!PhoneNormalizer.TryNormalize(phoneInput, out var phone))
            throw new ValidationException("phone_invalid", "phone");

        var now = DateTimeOffset.UtcNow;
        var since = now.AddMinutes(-OtpSendWindowMin);
        var recent = await db.Set<OtpCode>().CountAsync(x => x.Phone == phone && x.CreatedAt > since, ct);
        if (recent >= OtpSendLimit) throw new TooManyRequestsException("otp_rate_limit");

        var hourAgo = now.AddHours(-1);
        var globalCount = await db.Set<OtpCode>().CountAsync(x => x.CreatedAt > hourAgo, ct);
        if (globalCount >= OtpGlobalPerHour) throw new TooManyRequestsException("otp_rate_limit");

        // Действует только последний код.
        await db.Set<OtpCode>().Where(x => x.Phone == phone && x.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ConsumedAt, (DateTimeOffset?)now), ct);

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        db.Set<OtpCode>().Add(new OtpCode
        {
            Phone = phone, CodeHash = tokens.HashOtp(phone, code), ExpiresAt = now.AddMinutes(OtpMinutes)
        });
        await db.SaveChangesAsync(ct);

        await sms.SendAsync(phone, $"Жайлоо: ваш код {code}. Никому его не сообщайте.", ct);
    }

    public async Task<AuthResultDto> VerifyOtpAsync(VerifyOtpRequest req, string lang, CancellationToken ct)
    {
        if (!PhoneNormalizer.TryNormalize(req.Phone, out var phone))
            throw new ValidationException("phone_invalid", "phone");
        var code = req.Code?.Trim() ?? "";
        if (code.Length != 6 || !code.All(char.IsAsciiDigit))
            throw new ValidationException("otp_invalid", "code");

        var now = DateTimeOffset.UtcNow;
        var otp = await db.Set<OtpCode>()
            .Where(x => x.Phone == phone && x.ConsumedAt == null && x.ExpiresAt > now)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (otp is null) throw new ValidationException("otp_invalid", "code");
        var otpId = otp.Id;

        // Счётчик попыток увеличиваем атомарно ДО сравнения — иначе параллельным перебором можно обойти лимит.
        var rows = await db.Set<OtpCode>()
            .Where(x => x.Id == otpId && x.Attempts < OtpMaxAttempts && x.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Attempts, x => x.Attempts + 1), ct);
        if (rows == 0) throw new ValidationException("otp_invalid", "code");

        var expected = Encoding.UTF8.GetBytes(otp.CodeHash);
        var actual = Encoding.UTF8.GetBytes(tokens.HashOtp(phone, code));
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
            throw new ValidationException("otp_invalid", "code");

        var user = await users.FindByNameAsync(phone);
        if (user is null && !req.AcceptTerms)
            throw new ValidationException("consent_required", "acceptTerms");

        var consumed = await db.Set<OtpCode>().Where(x => x.Id == otpId && x.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ConsumedAt, (DateTimeOffset?)now), ct);
        if (consumed == 0) throw new ValidationException("otp_invalid", "code");

        var name = (req.Name ?? "").Trim();
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = phone, PhoneNumber = phone, PhoneNumberConfirmed = true,
                Name = name, Locale = lang == "ky" ? "ky" : "ru"
            };
            var created = await users.CreateAsync(user);
            if (!created.Succeeded)
                throw new InvalidOperationException(string.Join("; ", created.Errors.Select(e => e.Description)));
            await users.AddToRoleAsync(user, Roles.Tourist);
        }
        else if (user.Name.Length == 0 && name.Length > 0)
        {
            user.Name = name;
            await users.UpdateAsync(user);
        }

        return await IssueAsync(user, ct);
    }

    public async Task<AuthResultDto> RefreshAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) throw new UnauthorizedException("refresh_invalid");
        var hash = TokenService.HashRefreshToken(refreshToken);
        var now = DateTimeOffset.UtcNow;

        var rt = await db.Set<RefreshToken>().FirstOrDefaultAsync(x => x.TokenHash == hash, ct)
                 ?? throw new UnauthorizedException("refresh_invalid");

        if (rt.RevokedAt is not null)
        {
            // Повторное использование уже отозванного токена — возможна кража: закрываем все сессии пользователя.
            var uid = rt.UserId;
            await db.Set<RefreshToken>().Where(x => x.UserId == uid && x.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, (DateTimeOffset?)now), ct);
            throw new UnauthorizedException("refresh_invalid");
        }
        if (rt.ExpiresAt <= now) throw new UnauthorizedException("refresh_invalid");

        var id = rt.Id;
        var rows = await db.Set<RefreshToken>().Where(x => x.Id == id && x.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, (DateTimeOffset?)now), ct);
        if (rows == 0) throw new UnauthorizedException("refresh_invalid");

        var user = await users.FindByIdAsync(rt.UserId.ToString()) ?? throw new UnauthorizedException("refresh_invalid");
        return await IssueAsync(user, ct);
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return;
        var hash = TokenService.HashRefreshToken(refreshToken);
        var now = DateTimeOffset.UtcNow;
        await db.Set<RefreshToken>().Where(x => x.TokenHash == hash && x.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, (DateTimeOffset?)now), ct);
    }

    public async Task<UserDto> GetMeAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString()) ?? throw new NotFoundException();
        return await ToDtoAsync(user);
    }

    private async Task<AuthResultDto> IssueAsync(ApplicationUser user, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var roles = (await users.GetRolesAsync(user)).ToList();
        var access = tokens.CreateAccessToken(user.Id, user.PhoneNumber ?? "", roles, now);

        var refresh = TokenService.NewRefreshToken();
        db.Set<RefreshToken>().Add(new RefreshToken
        {
            UserId = user.Id, TokenHash = TokenService.HashRefreshToken(refresh), ExpiresAt = tokens.RefreshExpiry(now)
        });
        await db.SaveChangesAsync(ct);

        return new AuthResultDto(access, refresh, tokens.AccessSeconds, await ToDtoAsync(user));
    }

    private async Task<UserDto> ToDtoAsync(ApplicationUser u) =>
        new(u.Id, u.PhoneNumber ?? "", u.Name, u.Locale, (await users.GetRolesAsync(u)).ToList());
}
