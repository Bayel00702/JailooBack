namespace Jailoo.Application.Catalog;

public record RegionDto(Guid Id, string Slug, string Name, bool IsActive);
public record PhotoDto(string Url, int Width, int Height, bool IsCover);
public record LocationListItemDto(Guid Id, string Slug, string Name, string? CoverUrl, double Lat, double Lng);
public record LocationDetailDto(
    Guid Id, string Slug, string Name, string Description, string HowToGet, string ThingsToSee,
    string ImportantNotes, double Lat, double Lng, IReadOnlyList<PhotoDto> Photos);
public record ServiceDto(Guid Id, string Kind, string Name, int Price, string PriceUnit, int? MaxPeople);

public record UnitDto(Guid Id, string Name, int CapacityAdults, int CapacityChildren, int BasePrice, string? CoverUrl);
public record ReviewDto(int Rating, string Text, DateTimeOffset CreatedAt);
public record PropertyDetailDto(
    Guid Id, string Name, string Description, string Type, IReadOnlyList<string> Amenities,
    int CancellationDays, bool Verified, string LocationSlug, IReadOnlyList<PhotoDto> Photos,
    IReadOnlyList<UnitDto> Units, double? RatingAverage, int ReviewCount, IReadOnlyList<ReviewDto> Reviews);

public class SearchQuery
{
    public string? Location { get; set; }
    public DateOnly? CheckIn { get; set; }
    public DateOnly? CheckOut { get; set; }
    public int Adults { get; set; } = 2;
    public int Children { get; set; }
    /// <summary>yurt_camp | guesthouse | hotel | pansionat | camping | aframe</summary>
    public string? Type { get; set; }
    /// <summary>Максимальная средняя цена за ночь, сом.</summary>
    public int? PriceMax { get; set; }
}

public record SearchResultDto(
    Guid UnitId, string UnitName, Guid PropertyId, string PropertyName, string PropertyType, bool Verified,
    int CapacityAdults, int CapacityChildren, int Nights, int TotalPrice, int PricePerNight, string? CoverUrl);

public record CalendarDayDto(DateOnly Date, bool Available, int Price);

public class QuoteServiceItem
{
    public Guid ServiceId { get; set; }
    /// <summary>Число часов (per_hour) или штук (per_item); для остальных единиц игнорируется.</summary>
    public int Quantity { get; set; } = 1;
    /// <summary>Дата услуги — обязательна, в пределах проживания (включая день заезда и выезда).</summary>
    public DateOnly? Date { get; set; }
    /// <summary>Время «HH:mm». Обязательно для трансфера, экскурсии и конной прогулки.</summary>
    public string? Time { get; set; }
    /// <summary>Место встречи/подачи. Обязательно для трансфера.</summary>
    public string? MeetingPoint { get; set; }
    /// <summary>arrival | departure — только для трансфера.</summary>
    public string? Direction { get; set; }
    /// <summary>Сколько человек пользуется услугой; по умолчанию — все гости брони.</summary>
    public int? People { get; set; }
}

public class QuoteRequest
{
    public DateOnly? CheckIn { get; set; }
    public DateOnly? CheckOut { get; set; }
    public int Adults { get; set; } = 2;
    public int Children { get; set; }
    public List<Guid> UnitIds { get; set; } = [];
    public List<QuoteServiceItem> Services { get; set; } = [];
    public string? PromoCode { get; set; }
}

public record QuoteLineDto(
    string Kind, Guid? UnitId, Guid? ServiceId, string Name, DateOnly DateFrom, DateOnly DateTo,
    int Quantity, int UnitPrice, int LineTotal, int CommissionRateBp, int CommissionAmount,
    string? ServiceTime = null, string? MeetingPoint = null, string? Direction = null, int? People = null);
public record QuotePartnerDto(Guid PartnerId, string PartnerName, int PayOnSite);
public record QuoteDto(
    DateOnly CheckIn, DateOnly CheckOut, int Nights, IReadOnlyList<QuoteLineDto> Lines,
    int Subtotal, int Discount, int Total, int CommissionTotal, int AmountDueOnline, int PayOnSiteTotal,
    string PaymentMode, IReadOnlyList<QuotePartnerDto> Partners);
