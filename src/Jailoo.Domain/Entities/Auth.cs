using Jailoo.Domain.Common;

namespace Jailoo.Domain.Entities;

/// <summary>Одноразовый SMS-код. Хранится только хеш. Живёт 5 минут, максимум 5 попыток ввода.</summary>
public class OtpCode : BaseEntity
{
    public string Phone { get; set; } = "";
    public string CodeHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
}

/// <summary>Refresh-токен (хранится хеш). Ротация: при обновлении старый отзывается.</summary>
public class RefreshToken : BaseEntity
{
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}
