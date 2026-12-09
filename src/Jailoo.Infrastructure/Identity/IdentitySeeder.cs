using Jailoo.Application.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Jailoo.Infrastructure.Identity;

public static class IdentitySeeder
{
    /// <summary>Роли нужны всегда (не только в демо), иначе новый турист не получит роль.</summary>
    public static async Task EnsureRolesAsync(IServiceProvider sp)
    {
        var roles = sp.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var r in Roles.All)
            if (!await roles.RoleExistsAsync(r))
                await roles.CreateAsync(new IdentityRole<Guid>(r));
    }

    /// <summary>
    /// Первый боевой админ: телефон берётся из настройки Bootstrap:AdminPhone (переменная окружения Bootstrap__AdminPhone).
    /// Пользователь создаётся, если его нет, и получает роль admin. Без настройки ничего не происходит.
    /// </summary>
    public static async Task EnsureAdminAsync(IServiceProvider sp, string? phoneInput)
    {
        if (string.IsNullOrWhiteSpace(phoneInput)) return;
        if (!PhoneNormalizer.TryNormalize(phoneInput, out var phone))
            throw new InvalidOperationException("Bootstrap:AdminPhone: некорректный номер телефона");

        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByNameAsync(phone);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = phone, PhoneNumber = phone, PhoneNumberConfirmed = true, Name = "Администратор", Locale = "ru",
            };
            var created = await users.CreateAsync(user);
            if (!created.Succeeded)
                throw new InvalidOperationException(string.Join("; ", created.Errors.Select(e => e.Description)));
        }
        if (!await users.IsInRoleAsync(user, Roles.Admin)) await users.AddToRoleAsync(user, Roles.Admin);
    }
}
