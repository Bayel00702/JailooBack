using Jailoo.Domain.Common;
using Jailoo.Domain.Enums;

namespace Jailoo.Domain.Entities;

public class Booking : BaseEntity
{
    /// <summary>Читаемый код, например JL-27-0612-7KQ4.</summary>
    public string Code { get; set; } = "";
    public Guid UserId { get; set; }
    public BookingStatus Status { get; set; } = BookingStatus.PendingPayment;
    public DateOnly CheckIn { get; set; }
    public DateOnly CheckOut { get; set; }
    public int Adults { get; set; }
    public int Children { get; set; }
    public string ContactName { get; set; } = "";
    public string ContactPhone { get; set; } = "";
    public int Subtotal { get; set; }
    public int Discount { get; set; }
    public int Total { get; set; }
    public int CommissionTotal { get; set; }
    public int AmountDueOnline { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public Guid? PromoCodeId { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public List<BookingItem> Items { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
}

/// <summary>
/// Строка корзины, цены заморожены на момент брони.
/// Период [DateFrom, DateTo): DateTo не включается. Для услуги на один день DateTo = DateFrom + 1.
/// В БД период хранится в generated-колонке period (daterange) — на ней висит exclusion constraint.
/// </summary>
public class BookingItem : BaseEntity
{
    public Guid BookingId { get; set; }
    public Booking? Booking { get; set; }
    public BookingItemKind Kind { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? ServiceId { get; set; }
    public Guid PartnerId { get; set; }
    public DateOnly DateFrom { get; set; }
    public DateOnly DateTo { get; set; }
    public int Quantity { get; set; } = 1;
    public int UnitPrice { get; set; }
    public int LineTotal { get; set; }
    public int CommissionRateBp { get; set; }
    public int CommissionAmount { get; set; }
    public PartnerItemStatus PartnerStatus { get; set; } = PartnerItemStatus.Pending;

    // --- Детали услуги (null для проживания) ---
    /// <summary>Дата оказания услуги (в пределах проживания, включая день заезда и выезда).</summary>
    public DateOnly? ServiceDate { get; set; }
    public TimeOnly? ServiceTime { get; set; }
    /// <summary>Место встречи/подачи (обязательно для трансфера), до 200 символов.</summary>
    public string? MeetingPoint { get; set; }
    public TransferDirection? Direction { get; set; }
    /// <summary>Сколько человек пользуется услугой (для цены «за человека» и для водителя/гида).</summary>
    public int? People { get; set; }
    /// <summary>false при отмене/отказе/истечении — освобождает даты в exclusion constraint.</summary>
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Платёж или возврат. Возврат — отдельная строка со статусом Refunded (или Pending, пока провайдер не ответил)
/// и ссылкой RefundOfPaymentId на исходный платёж.
/// </summary>
public class Payment : BaseEntity
{
    public Guid BookingId { get; set; }
    public Booking? Booking { get; set; }
    public string Provider { get; set; } = "";
    public int Amount { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Created;
    public string? ProviderRef { get; set; }
    public string? RawJson { get; set; }
    public Guid? RefundOfPaymentId { get; set; }
}

public class Payout : BaseEntity
{
    public Guid PartnerId { get; set; }
    public Guid BookingId { get; set; }
    public int Amount { get; set; }
    public PayoutStatus Status { get; set; } = PayoutStatus.Planned;
    public DateTimeOffset? SentAt { get; set; }
}

public class Review : BaseEntity
{
    public Guid BookingId { get; set; }
    public Guid PropertyId { get; set; }
    public Guid UserId { get; set; }
    public int Rating { get; set; }
    public string Text { get; set; } = "";
    public ReviewStatus Status { get; set; } = ReviewStatus.Pending;
}

public class PromoCode : BaseEntity
{
    public string Code { get; set; } = "";
    public int DiscountPercent { get; set; }
    public Guid? UserId { get; set; }
    public int MaxUses { get; set; } = 1;
    public int UsedCount { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
}

/// <summary>Журнал аудита: кто, когда, что изменил (статусы, цены, ставки, возвраты, выплаты).</summary>
public class AuditLog : BaseEntity
{
    public Guid? ActorUserId { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    public string? FromValue { get; set; }
    public string? ToValue { get; set; }
    public string? DataJson { get; set; }
}
