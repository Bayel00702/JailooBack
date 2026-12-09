using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jailoo.Infrastructure.Identity;

/// <summary>Выпуск JWT (HS256) и refresh-токенов. Проверку JWT делает middleware JwtBearer в API.</summary>
public class TokenService(JwtOptions options)
{
    public string CreateAccessToken(Guid userId, string phone, IEnumerable<string> roles, DateTimeOffset now)
    {
        var header = new Dictionary<string, object> { ["alg"] = "HS256", ["typ"] = "JWT" };
        var payload = new Dictionary<string, object>
        {
            ["sub"] = userId.ToString(),
            ["jti"] = Guid.NewGuid().ToString("N"),
            ["iss"] = options.Issuer,
            ["aud"] = options.Audience,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["nbf"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(options.AccessMinutes).ToUnixTimeSeconds(),
            ["phone"] = phone,
            ["role"] = roles.ToArray(),
        };

        var h = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(header));
        var p = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload));
        var sig = HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Key), Encoding.ASCII.GetBytes($"{h}.{p}"));
        return $"{h}.{p}.{Base64Url.EncodeToString(sig)}";
    }

    public int AccessSeconds => options.AccessMinutes * 60;
    public DateTimeOffset RefreshExpiry(DateTimeOffset now) => now.AddDays(options.RefreshDays);

    public static string NewRefreshToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string HashRefreshToken(string token) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public string HashOtp(string phone, string code) =>
        Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Key), Encoding.UTF8.GetBytes($"{phone}:{code}")));
}
