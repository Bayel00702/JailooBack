using Microsoft.AspNetCore.Identity;

namespace Jailoo.Infrastructure.Identity;

/// <summary>Таблица profiles: Identity + имя и язык. Телефон — PhoneNumber, вход по OTP.</summary>
public class ApplicationUser : IdentityUser<Guid>
{
    public string Name { get; set; } = "";
    public string Locale { get; set; } = "ru"; // ru | ky
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public static class Roles
{
    public const string Tourist = "tourist";
    public const string Partner = "partner";
    public const string Admin = "admin";
    public static readonly string[] All = [Tourist, Partner, Admin];
}
