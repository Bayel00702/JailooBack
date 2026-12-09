using Jailoo.Domain.Common;
using Jailoo.Domain.Enums;

namespace Jailoo.Domain.Entities;

public class Region : BaseEntity
{
    public string Slug { get; set; } = "";
    public string NameRu { get; set; } = "";
    public string NameKy { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
    public List<Location> Locations { get; set; } = [];
}

public class Location : BaseEntity
{
    public Guid RegionId { get; set; }
    public Region? Region { get; set; }
    public string Slug { get; set; } = "";
    public string NameRu { get; set; } = "";
    public string NameKy { get; set; } = "";
    public string DescriptionRu { get; set; } = "";
    public string DescriptionKy { get; set; } = "";
    public string HowToGetRu { get; set; } = "";
    public string HowToGetKy { get; set; } = "";
    public string ThingsToSeeRu { get; set; } = "";
    public string ThingsToSeeKy { get; set; } = "";
    public string ImportantNotesRu { get; set; } = "";
    public string ImportantNotesKy { get; set; } = "";
    public double Lat { get; set; }
    public double Lng { get; set; }
    public bool IsPublished { get; set; }
}

public class Partner : BaseEntity
{
    /// <summary>Id пользователя (profiles / ASP.NET Identity).</summary>
    public Guid ProfileId { get; set; }
    public string DisplayName { get; set; } = "";
    public string Phone { get; set; } = "";
    public long? TelegramChatId { get; set; }
    public int CommissionRateBp { get; set; } = 1000;
    public int? IntroRateBp { get; set; }
    public DateOnly? IntroUntil { get; set; }
    /// <summary>Зашифровано через ASP.NET Core Data Protection; видит только админ.</summary>
    public string? PayoutDetailsEncrypted { get; set; }
    public PartnerStatus Status { get; set; } = PartnerStatus.Pending;
}

public class Property : BaseEntity
{
    public Guid PartnerId { get; set; }
    public Partner? Partner { get; set; }
    public Guid LocationId { get; set; }
    public Location? Location { get; set; }
    public PropertyType Type { get; set; }
    public string NameRu { get; set; } = "";
    public string NameKy { get; set; } = "";
    public string DescriptionRu { get; set; } = "";
    public string DescriptionKy { get; set; } = "";
    /// <summary>jsonb, например ["wifi","shower"].</summary>
    public string AmenitiesJson { get; set; } = "[]";
    public int CancellationDays { get; set; } = 7;
    public DateTimeOffset? VerifiedAt { get; set; }
    public bool IsPublished { get; set; }
    public List<Unit> Units { get; set; } = [];
}

public class Unit : BaseEntity
{
    public Guid PropertyId { get; set; }
    public Property? Property { get; set; }
    public string NameRu { get; set; } = "";
    public string NameKy { get; set; } = "";
    public int CapacityAdults { get; set; }
    public int CapacityChildren { get; set; }
    public int BasePrice { get; set; }
    public bool IsActive { get; set; } = true;
    public List<Rate> Rates { get; set; } = [];
    public List<BlockedDate> BlockedDates { get; set; } = [];
}

/// <summary>Сезонный тариф. DateFrom и DateTo — оба ВКЛЮЧИТЕЛЬНО (ночи с DateFrom по DateTo).</summary>
public class Rate : BaseEntity
{
    public Guid UnitId { get; set; }
    public DateOnly DateFrom { get; set; }
    public DateOnly DateTo { get; set; }
    public int PricePerNight { get; set; }
    public int MinNights { get; set; } = 1;
}

/// <summary>Блокировка дат партнёром. Период [DateFrom, DateTo) — DateTo НЕ включается (как check_out).</summary>
public class BlockedDate : BaseEntity
{
    public Guid UnitId { get; set; }
    public DateOnly DateFrom { get; set; }
    public DateOnly DateTo { get; set; }
    public string? Reason { get; set; }
}

public class Service : BaseEntity
{
    public Guid PartnerId { get; set; }
    public Partner? Partner { get; set; }
    public Guid? LocationId { get; set; }
    public Guid? PropertyId { get; set; }
    public ServiceKind Kind { get; set; }
    public string NameRu { get; set; } = "";
    public string NameKy { get; set; } = "";
    public int Price { get; set; }
    public PriceUnit PriceUnit { get; set; }
    public int? CommissionRateBp { get; set; }
    public int? MaxPeople { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Photo : BaseEntity
{
    public PhotoOwnerType OwnerType { get; set; }
    public Guid OwnerId { get; set; }
    public string CloudinaryPublicId { get; set; } = "";
    public string Url { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public int SortOrder { get; set; }
    public bool IsCover { get; set; }
}
