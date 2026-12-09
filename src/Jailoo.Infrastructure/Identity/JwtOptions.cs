using Microsoft.Extensions.Configuration;

namespace Jailoo.Infrastructure.Identity;

public sealed class JwtOptions
{
    public string Key { get; init; } = "";
    public string Issuer { get; init; } = "jailoo-api";
    public string Audience { get; init; } = "jailoo-clients";
    public int AccessMinutes { get; init; } = 15;
    public int RefreshDays { get; init; } = 30;

    public static JwtOptions FromConfiguration(IConfiguration c)
    {
        var key = c["Jwt:Key"];
        if (string.IsNullOrWhiteSpace(key) || key.Length < 32)
            throw new InvalidOperationException(
                "Jwt:Key не задан (нужно минимум 32 символа). Для разработки выполните в PowerShell:\n" +
                "dotnet user-secrets set \"Jwt:Key\" ([Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))) --project src\\Jailoo.Api");

        return new JwtOptions
        {
            Key = key,
            Issuer = c["Jwt:Issuer"] ?? "jailoo-api",
            Audience = c["Jwt:Audience"] ?? "jailoo-clients",
            AccessMinutes = int.TryParse(c["Jwt:AccessMinutes"], out var a) ? a : 15,
            RefreshDays = int.TryParse(c["Jwt:RefreshDays"], out var r) ? r : 30,
        };
    }
}
