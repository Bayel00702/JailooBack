using Jailoo.Application.Pricing;

namespace Jailoo.Application.Availability;

/// <summary>Период [From, To): To не включается.</summary>
public readonly record struct DatePeriod(DateOnly From, DateOnly To)
{
    public bool Overlaps(DatePeriod o) => From < o.To && o.From < To;
}

public enum AvailabilityResult { Available, UnitInactive, PropertyUnpublished, Capacity, Blocked, Busy, MinNights }

public record UnitAvailabilityInput(
    bool UnitActive, bool PropertyPublished, int CapacityAdults, int CapacityChildren,
    IReadOnlyList<DatePeriod> BlockedPeriods,
    IReadOnlyList<DatePeriod> ActiveBookingPeriods,   // pending (не истёкшие), paid, confirmed, completed
    IReadOnlyList<RateInfo> Rates);

/// <summary>Правила доступности юнита (ТЗ, раздел 6). Окончательную защиту от гонок даёт exclusion constraint в БД.</summary>
public static class AvailabilityRules
{
    public static AvailabilityResult Check(UnitAvailabilityInput u, DatePeriod stay, int adults, int children)
    {
        if (!u.UnitActive) return AvailabilityResult.UnitInactive;
        if (!u.PropertyPublished) return AvailabilityResult.PropertyUnpublished;
        if (adults > u.CapacityAdults || adults + children > u.CapacityAdults + u.CapacityChildren)
            return AvailabilityResult.Capacity;
        if (u.BlockedPeriods.Any(stay.Overlaps)) return AvailabilityResult.Blocked;
        if (u.ActiveBookingPeriods.Any(stay.Overlaps)) return AvailabilityResult.Busy;

        var nights = stay.To.DayNumber - stay.From.DayNumber;
        var minNights = u.Rates.Where(r => r.DateFrom <= stay.From && stay.From <= r.DateTo)
                               .OrderByDescending(r => r.DateFrom)
                               .Select(r => r.MinNights).DefaultIfEmpty(1).First();
        return nights < minNights ? AvailabilityResult.MinNights : AvailabilityResult.Available;
    }
}
