using Jailoo.Application.Cabinet;

namespace Jailoo.Application.Admin;

// ---------------------------------------------------------------- партнёры

public class AdminPartnersQuery
{
    /// <summary>pending | active | blocked</summary>
    public string? Status { get; set; }
    /// <summary>Поиск по названию или телефону.</summary>
    public string? Q { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public record AdminPartnerDto(
    Guid Id, string DisplayName, string Phone, string Status, int CommissionRateBp, int? IntroRateBp,
    DateOnly? IntroUntil, bool TelegramLinked, int PropertiesCount, DateTimeOffset CreatedAt);

public class CreatePartnerInput
{
    /// <summary>Телефон хозяина (он войдёт по SMS-коду). Если пользователя нет — будет создан.</summary>
    public string? Phone { get; set; }
    public string? DisplayName { get; set; }
    /// <summary>Комиссия в базисных пунктах (1000 = 10%). По умолчанию 1000.</summary>
    public int? CommissionRateBp { get; set; }
}

public class UpdatePartnerInput
{
    public string? DisplayName { get; set; }
    /// <summary>pending | active | blocked</summary>
    public string? Status { get; set; }
    public int? CommissionRateBp { get; set; }
    /// <summary>Льготная комиссия для новичков: действует до introUntil.</summary>
    public int? IntroRateBp { get; set; }
    public DateOnly? IntroUntil { get; set; }
    public bool? ClearIntro { get; set; }
}

// ---------------------------------------------------------------- объекты (модерация)

public class AdminPropertiesQuery
{
    public bool? Published { get; set; }
    public bool? Verified { get; set; }
    public Guid? PartnerId { get; set; }
    public string? Q { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public record AdminPropertyDto(
    Guid Id, Guid PartnerId, string PartnerName, string LocationName, string Name, string Type,
    bool IsPublished, bool Verified, int ActiveUnits, DateTimeOffset CreatedAt);

public class ModerateInput
{
    /// <summary>Показывать объект в каталоге. Нужен активный партнёр и хотя бы один активный юнит.</summary>
    public bool? IsPublished { get; set; }
    /// <summary>Отметка «проверено».</summary>
    public bool? Verified { get; set; }
}

// ---------------------------------------------------------------- брони

public class AdminBookingsQuery
{
    public string? Status { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    /// <summary>Поиск по коду брони, телефону или имени гостя.</summary>
    public string? Q { get; set; }
    public Guid? PartnerId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public record AdminBookingListItemDto(
    Guid Id, string Code, string Status, DateOnly CheckIn, DateOnly CheckOut, string GuestName, string GuestPhone,
    int Total, int AmountDueOnline, string PaymentMode, IReadOnlyList<string> Partners, DateTimeOffset CreatedAt);

public record AdminBookingItemDto(
    string Kind, string Name, string PartnerName, DateOnly DateFrom, DateOnly DateTo, int Quantity,
    int LineTotal, int Commission, string PartnerStatus,
    DateOnly? ServiceDate = null, string? ServiceTime = null, string? MeetingPoint = null,
    string? Direction = null, int? People = null);

public record AdminPaymentDto(Guid Id, string Provider, int Amount, string Status, string? ProviderRef, bool IsRefund, DateTimeOffset CreatedAt);

public record AdminAuditDto(string Action, string? From, string? To, Guid? ActorUserId, string? Data, DateTimeOffset CreatedAt);

public record AdminBookingDetailDto(
    Guid Id, string Code, string Status, Guid UserId, DateOnly CheckIn, DateOnly CheckOut, int Adults, int Children,
    string GuestName, string GuestPhone, int Subtotal, int Discount, int Total, int CommissionTotal, int AmountDueOnline,
    string PaymentMode, DateTimeOffset? ExpiresAt, DateTimeOffset CreatedAt,
    IReadOnlyList<AdminBookingItemDto> Items, IReadOnlyList<AdminPaymentDto> Payments, IReadOnlyList<AdminAuditDto> Audit);

// ---------------------------------------------------------------- выплаты

public class PayoutsQuery
{
    /// <summary>planned | sent | failed</summary>
    public string? Status { get; set; }
    public Guid? PartnerId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public record PayoutDto(
    Guid Id, Guid PartnerId, string PartnerName, Guid BookingId, string BookingCode, int Amount,
    string Status, DateTimeOffset? SentAt, DateTimeOffset CreatedAt);

public record GeneratePayoutsResult(int Created, int TotalAmount);

public class SetPayoutStatusInput
{
    /// <summary>planned | sent | failed</summary>
    public string? Status { get; set; }
}

// ---------------------------------------------------------------- промокоды

public record PromoCodeDto(
    Guid Id, string Code, int DiscountPercent, Guid? UserId, int MaxUses, int UsedCount, DateTimeOffset? ExpiresAt, bool Active);

public class CreatePromoInput
{
    public string? Code { get; set; }
    /// <summary>Скидка, процентов (1–50).</summary>
    public int DiscountPercent { get; set; }
    /// <summary>Личный промокод: только для этого пользователя.</summary>
    public Guid? UserId { get; set; }
    public int MaxUses { get; set; } = 1;
    public DateTimeOffset? ExpiresAt { get; set; }
}

// ---------------------------------------------------------------- отчёты

public record StatusCountDto(string Status, int Count, int Total);
public record TopPartnerDto(Guid PartnerId, string Name, int Bookings, int Gross, int Commission);

/// <summary>Период по дате создания брони. Валовая сумма и комиссия — по броням paid/confirmed/completed.</summary>
public record SummaryReportDto(
    DateOnly From, DateOnly To, IReadOnlyList<StatusCountDto> BookingsByStatus,
    int Gross, int Commission, int Discounts, int OnlineCollected, int Refunded,
    int PayoutsPlanned, int PayoutsSent, IReadOnlyList<TopPartnerDto> TopPartners);
