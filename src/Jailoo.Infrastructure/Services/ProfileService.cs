using System.Net.Mail;
using Jailoo.Application.Common;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

/// <summary>Профиль: email туриста нужен для писем (ваучер, подтверждение).</summary>
public class ProfileService(AppDbContext db)
{
    public async Task SetEmailAsync(Guid userId, string? email, CancellationToken ct)
    {
        var value = (email ?? "").Trim();
        if (value.Length is 0 or > 200 || !MailAddress.TryCreate(value, out var addr) || addr.Address != value)
            throw new ValidationException("email_invalid", "email");

        var normalized = value.ToUpperInvariant();
        var rows = await db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Email, value).SetProperty(u => u.NormalizedEmail, normalized), ct);
        if (rows == 0) throw new NotFoundException();
    }
}
