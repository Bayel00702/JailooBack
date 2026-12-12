using Jailoo.Domain.Enums;

namespace Jailoo.Application.Pricing;

/// <summary>Тариф: DateFrom и DateTo — оба включительно (ночи).</summary>
public record RateInfo(DateOnly DateFrom, DateOnly DateTo, int PricePerNight, int MinNights = 1);

/// <summary>Комиссионная политика партнёра. Пока вводный период не истёк — действует IntroRateBp.</summary>
public record CommissionPolicy(int PartnerRateBp, int? IntroRateBp = null, DateOnly? IntroUntil = null)
{
    public int Effective(int? serviceRateBp, DateOnly today)
    {
        if (IntroRateBp is not null && IntroUntil is not null && today <= IntroUntil)
            return IntroRateBp.Value;
        return serviceRateBp ?? PartnerRateBp;
    }
}

public record UnitSelection(
    Guid UnitId, Guid PartnerId, int BasePrice, IReadOnlyList<RateInfo> Rates, CommissionPolicy Policy);

/// <summary>Проверенные детали одной строки-услуги: когда, где, сколько человек.</summary>
public record ServiceDetails(DateOnly Date, TimeOnly? Time, string? MeetingPoint, TransferDirection? Direction, int People);

public record ServiceSelection(
    Guid ServiceId, Guid PartnerId, int Price, PriceUnit PriceUnit, int? ServiceRateBp,
    CommissionPolicy Policy, int Quantity = 1, ServiceDetails? Details = null);

public record PricingRequest(
    DateOnly CheckIn, DateOnly CheckOut, int Adults, int Children,
    IReadOnlyList<UnitSelection> Units, IReadOnlyList<ServiceSelection> Services,
    PaymentMode PaymentMode, DateOnly Today, int PromoPercent = 0);

public record PricedLine(
    BookingItemKind Kind, Guid? UnitId, Guid? ServiceId, Guid PartnerId,
    DateOnly DateFrom, DateOnly DateTo, int Quantity, int UnitPrice, int LineTotal,
    int CommissionRateBp, int CommissionAmount, ServiceDetails? Details = null);

public record Quote(
    IReadOnlyList<PricedLine> Lines, int Subtotal, int Discount, int Total,
    int CommissionTotal, int AmountDueOnline, PaymentMode PaymentMode,
    IReadOnlyDictionary<Guid, int> OnSiteByPartner);
