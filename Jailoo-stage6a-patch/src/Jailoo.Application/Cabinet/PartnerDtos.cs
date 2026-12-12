namespace Jailoo.Application.Cabinet;

public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public record PartnerProfileDto(
    Guid Id, string DisplayName, string Phone, string Status,
    int CommissionRateBp, int? IntroRateBp, DateOnly? IntroUntil, bool TelegramLinked);

// ---------------------------------------------------------------- брони

public class PartnerBookingsQuery
{
    /// <summary>paid | confirmed | completed | cancelled | rejected | refunded</summary>
    public string? Status { get; set; }
    /// <summary>Фильтр по дате заезда: с (включительно).</summary>
    public DateOnly? From { get; set; }
    /// <summary>Фильтр по дате заезда: по (включительно).</summary>
    public DateOnly? To { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

/// <summary>Контакт гостя показывается только для оплаченных/подтверждённых/завершённых броней.</summary>
public record PartnerBookingListItemDto(
    Guid Id, string Code, string Status, DateOnly CheckIn, DateOnly CheckOut,
    string GuestName, string? GuestPhone, int MyTotal, int MyOnSite, string MyStatus, DateTimeOffset CreatedAt);

public record PartnerBookingItemDto(
    string Kind, string Name, DateOnly DateFrom, DateOnly DateTo, int Quantity,
    int LineTotal, int Commission, string PartnerStatus,
    DateOnly? ServiceDate = null, string? ServiceTime = null, string? MeetingPoint = null,
    string? Direction = null, int? People = null);

public record PartnerBookingDetailDto(
    Guid Id, string Code, string Status, DateOnly CheckIn, DateOnly CheckOut, int Adults, int Children,
    string GuestName, string? GuestPhone, string PaymentMode,
    int MyTotal, int MyCommission, int MyOnSite, string MyStatus,
    IReadOnlyList<PartnerBookingItemDto> Items, DateTimeOffset CreatedAt);

// ---------------------------------------------------------------- объекты

public record PartnerUnitDto(
    Guid Id, string NameRu, string NameKy, int CapacityAdults, int CapacityChildren, int BasePrice, bool IsActive);

public record PartnerPropertyDto(
    Guid Id, Guid LocationId, string LocationName, string Type, string NameRu, string NameKy,
    string DescriptionRu, string DescriptionKy, IReadOnlyList<string> Amenities, int CancellationDays,
    bool IsPublished, bool Verified, IReadOnlyList<PartnerUnitDto> Units);

/// <summary>Создание: обязательны locationId, type, nameRu. Изменение: передайте только то, что меняется.</summary>
public class PropertyInput
{
    public Guid? LocationId { get; set; }
    /// <summary>yurt_camp | guesthouse | hotel | pansionat | camping | aframe</summary>
    public string? Type { get; set; }
    public string? NameRu { get; set; }
    public string? NameKy { get; set; }
    public string? DescriptionRu { get; set; }
    public string? DescriptionKy { get; set; }
    /// <summary>Коды удобств: wifi, shower, parking ...</summary>
    public List<string>? Amenities { get; set; }
    public int? CancellationDays { get; set; }
}

/// <summary>Создание: обязательны nameRu, capacityAdults, basePrice. Изменение: только меняемые поля.</summary>
public class UnitInput
{
    public string? NameRu { get; set; }
    public string? NameKy { get; set; }
    public int? CapacityAdults { get; set; }
    public int? CapacityChildren { get; set; }
    public int? BasePrice { get; set; }
    public bool? IsActive { get; set; }
}

public class RateInput
{
    public DateOnly? DateFrom { get; set; }
    /// <summary>Включительно (последняя ночь сезона).</summary>
    public DateOnly? DateTo { get; set; }
    public int PricePerNight { get; set; }
    public int MinNights { get; set; } = 1;
}
public record RateDto(Guid Id, DateOnly DateFrom, DateOnly DateTo, int PricePerNight, int MinNights);

public class BlockInput
{
    public DateOnly? DateFrom { get; set; }
    /// <summary>Не включается (как дата выезда).</summary>
    public DateOnly? DateTo { get; set; }
    public string? Reason { get; set; }
}
public record BlockDto(Guid Id, DateOnly DateFrom, DateOnly DateTo, string? Reason);

/// <summary>booking — оплаченная/подтверждённая бронь; hold — удержание до оплаты (15 мин); block — закрыто хозяином.</summary>
public record OccupancyDto(string Kind, DateOnly DateFrom, DateOnly DateTo, string? BookingCode, string? Status, string? Reason);

// ---------------------------------------------------------------- услуги

public record PartnerServiceDto(
    Guid Id, string Kind, string NameRu, string NameKy, int Price, string PriceUnit, int? MaxPeople,
    Guid? LocationId, Guid? PropertyId, bool IsActive);

/// <summary>Создание: обязательны kind, nameRu, price, priceUnit и locationId или propertyId.</summary>
public class ServiceInput
{
    /// <summary>meal | transfer | tour | horse | rental</summary>
    public string? Kind { get; set; }
    public string? NameRu { get; set; }
    public string? NameKy { get; set; }
    public int? Price { get; set; }
    /// <summary>per_person | per_person_day | per_group | per_item</summary>
    public string? PriceUnit { get; set; }
    public int? MaxPeople { get; set; }
    public Guid? LocationId { get; set; }
    public Guid? PropertyId { get; set; }
    public bool? IsActive { get; set; }
}
