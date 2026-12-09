using System.Text.RegularExpressions;
using Jailoo.Application.Common;
using Jailoo.Domain.Enums;

namespace Jailoo.Application.Cabinet;

/// <summary>Чистые правила кабинета хозяина (без БД): удобно тестировать.</summary>
public static class PartnerRules
{
    private static readonly Regex AmenityRx = new("^[a-z0-9_]{1,32}$", RegexOptions.Compiled);
    public const int MaxPrice = 1_000_000;

    // ------------------------------------------------------------ брони

    /// <summary>Хозяин не видит брони, которые ещё не оплачены (удержания) и истёкшие.</summary>
    public static bool IsVisibleToPartner(BookingStatus s) => s is not (BookingStatus.PendingPayment or BookingStatus.Expired);

    /// <summary>Контакты гостя — только пока бронь действует после оплаты.</summary>
    public static bool GuestContactVisible(BookingStatus s) =>
        s is BookingStatus.Paid or BookingStatus.Confirmed or BookingStatus.Completed;

    public static string MyStatus(IEnumerable<PartnerItemStatus> mine)
    {
        var list = mine.ToList();
        if (list.Any(s => s == PartnerItemStatus.Rejected)) return "rejected";
        if (list.Count > 0 && list.All(s => s == PartnerItemStatus.Confirmed)) return "confirmed";
        return "pending";
    }

    /// <summary>Сколько гость доплатит хозяину на месте: в режиме deposit — всё, кроме комиссии; в full — ничего.</summary>
    public static int OnSite(PaymentMode mode, int lineTotal, int commission) =>
        mode == PaymentMode.Deposit ? Math.Max(0, lineTotal - commission) : 0;

    // ------------------------------------------------------------ текстовые поля

    public static string RequiredName(string? value, string field)
    {
        var v = (value ?? "").Trim();
        if (v.Length is < 2 or > 120) throw new ValidationException("name_invalid", field);
        return v;
    }

    public static string OptionalName(string? value, string field)
    {
        var v = (value ?? "").Trim();
        if (v.Length > 0 && v.Length is < 2 or > 120) throw new ValidationException("name_invalid", field);
        return v;
    }

    public static string Description(string? value, string field)
    {
        var v = (value ?? "").Trim();
        if (v.Length > 4000) throw new ValidationException("description_invalid", field);
        return v;
    }

    public static string? Reason(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length > 200) throw new ValidationException("reason_invalid", "reason");
        return v.Length == 0 ? null : v;
    }

    public static List<string> Amenities(IEnumerable<string>? items)
    {
        var list = (items ?? []).Select(a => (a ?? "").Trim().ToLowerInvariant()).Where(a => a.Length > 0).Distinct().ToList();
        if (list.Count > 30 || list.Any(a => !AmenityRx.IsMatch(a))) throw new ValidationException("amenities_invalid", "amenities");
        return list;
    }

    public static int CancellationDays(int value)
    {
        if (value is < 0 or > 60) throw new ValidationException("cancellation_days_invalid", "cancellationDays");
        return value;
    }

    // ------------------------------------------------------------ числа и даты

    public static int Price(int value, string field, bool allowZero = false)
    {
        if (value < (allowZero ? 0 : 1) || value > MaxPrice) throw new ValidationException("price_invalid", field);
        return value;
    }

    public static void UnitCapacity(int adults, int children)
    {
        if (adults is < 1 or > 50) throw new ValidationException("capacity_invalid", "capacityAdults");
        if (children is < 0 or > 50) throw new ValidationException("capacity_invalid", "capacityChildren");
    }

    /// <summary>Сезонный тариф: даты включительно, не в прошлом, не дальше трёх лет вперёд.</summary>
    public static void Rate(DateOnly from, DateOnly to, int pricePerNight, int minNights, DateOnly today)
    {
        if (to < from || to < today || to > today.AddYears(3)) throw new ValidationException("rate_invalid", "dateTo");
        if (minNights is < 1 or > 30) throw new ValidationException("rate_invalid", "minNights");
        Price(pricePerNight, "pricePerNight");
    }

    /// <summary>Блокировка [from, to): не в прошлом, не дальше двух лет, не длиннее года.</summary>
    public static void Block(DateOnly from, DateOnly to, DateOnly today)
    {
        if (from < today || to <= from || to > today.AddYears(2) || to.DayNumber - from.DayNumber > 366)
            throw new ValidationException("block_invalid", "dateTo");
    }

    // ------------------------------------------------------------ услуги

    public static void ServiceScope(Guid? locationId, Guid? propertyId)
    {
        if (locationId is null && propertyId is null) throw new ValidationException("service_scope_invalid", "locationId");
    }

    public static int? MaxPeople(int? value)
    {
        if (value is null) return null;
        if (value is < 1 or > 100) throw new ValidationException("max_people_invalid", "maxPeople");
        return value;
    }
}
