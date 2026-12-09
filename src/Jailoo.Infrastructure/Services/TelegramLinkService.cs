using System.Security.Cryptography;
using Jailoo.Application.Common;
using Jailoo.Application.Notifications;
using Jailoo.Domain.Entities;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

public record TelegramLinkResult(string Code, string? Link, DateTimeOffset ExpiresAt);

/// <summary>Создаёт одноразовый код привязки Telegram: ссылка t.me/бот?start=КОД.</summary>
public class TelegramLinkService(AppDbContext db, TelegramSettings settings)
{
    private const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    public async Task<TelegramLinkResult> CreateAsync(Guid partnerId, CancellationToken ct)
    {
        if (!await db.Partners.AnyAsync(p => p.Id == partnerId, ct)) throw new NotFoundException();

        // Старые неиспользованные коды этого партнёра больше не нужны.
        await db.TelegramLinkCodes.Where(c => c.PartnerId == partnerId && c.UsedAt == null).ExecuteDeleteAsync(ct);

        var chars = new char[10];
        for (var i = 0; i < chars.Length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        var code = new string(chars);
        var expires = DateTimeOffset.UtcNow.AddHours(24);

        db.TelegramLinkCodes.Add(new TelegramLinkCode { PartnerId = partnerId, Code = code, ExpiresAt = expires });
        await db.SaveChangesAsync(ct);

        var link = string.IsNullOrWhiteSpace(settings.BotUsername)
            ? null
            : $"https://t.me/{settings.BotUsername.Trim().TrimStart('@')}?start={code}";
        return new TelegramLinkResult(code, link, expires);
    }
}
