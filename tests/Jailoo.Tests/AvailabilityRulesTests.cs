using Jailoo.Application.Availability;
using Jailoo.Application.Pricing;
using Xunit;

namespace Jailoo.Tests;

public class AvailabilityRulesTests
{
    private static DatePeriod P(int d1, int d2) => new(new(2027, 6, d1), new(2027, 6, d2));

    private static UnitAvailabilityInput U(
        DatePeriod[]? blocked = null, DatePeriod[]? busy = null, RateInfo[]? rates = null,
        bool active = true, bool published = true) =>
        new(active, published, 4, 2, blocked ?? [], busy ?? [], rates ?? []);

    [Fact] public void Free_unit_is_available() =>
        Assert.Equal(AvailabilityResult.Available, AvailabilityRules.Check(U(), P(12, 14), 2, 0));

    [Fact] public void Overlap_with_booking_is_busy() =>
        Assert.Equal(AvailabilityResult.Busy, AvailabilityRules.Check(U(busy: [P(13, 16)]), P(12, 14), 2, 0));

    [Fact] public void Overlap_with_block_is_blocked() =>
        Assert.Equal(AvailabilityResult.Blocked, AvailabilityRules.Check(U(blocked: [P(10, 13)]), P(12, 14), 2, 0));

    [Fact] public void Checkout_day_equals_next_checkin_is_allowed() =>
        Assert.Equal(AvailabilityResult.Available, AvailabilityRules.Check(U(busy: [P(14, 16)]), P(12, 14), 2, 0));

    [Fact] public void Checkin_day_equals_previous_checkout_is_allowed() =>
        Assert.Equal(AvailabilityResult.Available, AvailabilityRules.Check(U(busy: [P(10, 12)]), P(12, 14), 2, 0));

    [Fact] public void Min_nights_enforced() =>
        Assert.Equal(AvailabilityResult.MinNights, AvailabilityRules.Check(
            U(rates: [new RateInfo(new(2027, 6, 1), new(2027, 6, 30), 4000, MinNights: 3)]), P(12, 14), 2, 0));

    [Theory]
    [InlineData(5, 0)]   // взрослых больше вместимости
    [InlineData(4, 3)]   // всего больше 6
    public void Capacity_checked(int adults, int children) =>
        Assert.Equal(AvailabilityResult.Capacity, AvailabilityRules.Check(U(), P(12, 14), adults, children));

    [Fact] public void Inactive_unit_and_unpublished_property_rejected()
    {
        Assert.Equal(AvailabilityResult.UnitInactive, AvailabilityRules.Check(U(active: false), P(12, 14), 2, 0));
        Assert.Equal(AvailabilityResult.PropertyUnpublished, AvailabilityRules.Check(U(published: false), P(12, 14), 2, 0));
    }
}
