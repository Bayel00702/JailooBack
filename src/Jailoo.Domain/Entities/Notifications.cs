using Jailoo.Domain.Common;

namespace Jailoo.Domain.Entities;

/// <summary>Одноразовый код привязки Telegram партнёра (ссылка t.me/бот?start=КОД). Живёт 24 часа.</summary>
public class TelegramLinkCode : BaseEntity
{
    public Guid PartnerId { get; set; }
    public string Code { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}

/// <summary>
/// Журнал отправленных уведомлений. Уникален по (BookingId, Kind, RecipientId), поэтому одно и то же
/// уведомление не уходит дважды. RecipientId — партнёр (Telegram) или турист (email).
/// </summary>
public class BookingNotice : BaseEntity
{
    public Guid BookingId { get; set; }
    public string Kind { get; set; } = "";
    public Guid RecipientId { get; set; }
    public string Channel { get; set; } = "";
    public long? ChatId { get; set; }
    public long? MessageId { get; set; }
    public DateTimeOffset SentAt { get; set; }
}
