using Jailoo.Application.Common;
using Jailoo.Application.Cabinet;
using Jailoo.Domain.Enums;
using Xunit;

namespace Jailoo.Tests;

public class PartnerRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);

    [Theory]
    [InlineData(BookingStatus.PendingPayment, false)]
    [InlineData(BookingStatus.Expired, false)]
    [InlineData(BookingStatus.Paid, true)]
    [InlineData(BookingStatus.Confirmed, true)]
    [InlineData(BookingStatus.Completed, true)]
    [InlineData(BookingStatus.Cancelled, true)]
    [InlineData(BookingStatus.Rejected, true)]
    [InlineData(BookingStatus.Refunded, true)]
    public void Partner_sees_only_paid_bookings(BookingStatus status, bool visible) =>
        Assert.Equal(visible, PartnerRules.IsVisibleToPartner(status));

    [Theory]
    [InlineData(BookingStatus.Paid, true)]
    [InlineData(BookingStatus.Confirmed, true)]
    [InlineData(BookingStatus.Completed, true)]
    [InlineData(BookingStatus.Cancelled, false)]
    [InlineData(BookingStatus.Rejected, false)]
    [InlineData(BookingStatus.Refunded, false)]
    public void Guest_contact_is_shown_only_for_active_bookings(BookingStatus status, bool shown) =>
        Assert.Equal(shown, PartnerRules.GuestContactVisible(status));

    [Fact]
    public void My_status_is_aggregated_from_items()
    {
        Assert.Equal("pending", PartnerRules.MyStatus([PartnerItemStatus.Pending, PartnerItemStatus.Confirmed]));
        Assert.Equal("confirmed", PartnerRules.MyStatus([PartnerItemStatus.Confirmed, PartnerItemStatus.Confirmed]));
        Assert.Equal("rejected", PartnerRules.MyStatus([PartnerItemStatus.Confirmed, PartnerItemStatus.Rejected]));
        Assert.Equal("pending", PartnerRules.MyStatus([]));
    }

    [Fact]
    public void On_site_amount_depends_on_payment_mode()
    {
        Assert.Equal(6300, PartnerRules.OnSite(PaymentMode.Deposit, 7000, 700));
        Assert.Equal(0, PartnerRules.OnSite(PaymentMode.Full, 7000, 700));
        Assert.Equal(0, PartnerRules.OnSite(PaymentMode.Deposit, 500, 700)); // не уходит в минус
    }

    [Theory]
    [InlineData("Юрта №1", "Юрта №1")]
    [InlineData("  Юрта  ", "Юрта")]
    public void Required_name_is_trimmed(string input, string expected) =>
        Assert.Equal(expected, PartnerRules.RequiredName(input, "nameRu"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" а ")]
    public void Required_name_rejects_empty_or_short(string? input)
    {
        var ex = Assert.Throws<ValidationException>(() => PartnerRules.RequiredName(input, "nameRu"));
        Assert.Equal("name_invalid", ex.Code);
        Assert.Equal("nameRu", ex.Field);
    }

    [Fact]
    public void Required_name_rejects_too_long() =>
        Assert.Throws<ValidationException>(() => PartnerRules.RequiredName(new string('а', 121), "nameRu"));

    [Fact]
    public void Optional_name_may_be_empty_but_not_one_char()
    {
        Assert.Equal("", PartnerRules.OptionalName(null, "nameKy"));
        Assert.Equal("", PartnerRules.OptionalName("  ", "nameKy"));
        Assert.Throws<ValidationException>(() => PartnerRules.OptionalName("а", "nameKy"));
    }

    [Fact]
    public void Amenities_are_normalized_and_validated()
    {
        Assert.Equal(new[] { "wifi", "shower" }, PartnerRules.Amenities([" WiFi ", "shower", "wifi", ""]).ToArray());
        Assert.Empty(PartnerRules.Amenities(null));
        Assert.Throws<ValidationException>(() => PartnerRules.Amenities(["bad value"]));
        Assert.Throws<ValidationException>(() => PartnerRules.Amenities(["душ"]));
        Assert.Throws<ValidationException>(() => PartnerRules.Amenities(Enumerable.Range(0, 31).Select(i => "a" + i)));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(60, true)]
    [InlineData(-1, false)]
    [InlineData(61, false)]
    public void Cancellation_days_are_limited(int days, bool ok)
    {
        if (ok) Assert.Equal(days, PartnerRules.CancellationDays(days));
        else Assert.Throws<ValidationException>(() => PartnerRules.CancellationDays(days));
    }

    [Theory]
    [InlineData(1, false, true)]
    [InlineData(1_000_000, false, true)]
    [InlineData(0, false, false)]
    [InlineData(0, true, true)]
    [InlineData(1_000_001, false, false)]
    [InlineData(-5, true, false)]
    public void Price_limits(int price, bool allowZero, bool ok)
    {
        if (ok) Assert.Equal(price, PartnerRules.Price(price, "price", allowZero));
        else Assert.Throws<ValidationException>(() => PartnerRules.Price(price, "price", allowZero));
    }

    [Fact]
    public void Unit_capacity_limits()
    {
        PartnerRules.UnitCapacity(2, 0);
        Assert.Throws<ValidationException>(() => PartnerRules.UnitCapacity(0, 0));
        Assert.Throws<ValidationException>(() => PartnerRules.UnitCapacity(2, -1));
        Assert.Throws<ValidationException>(() => PartnerRules.UnitCapacity(51, 0));
    }

    [Fact]
    public void Rate_validation()
    {
        PartnerRules.Rate(Today, Today.AddDays(30), 4000, 2, Today);
        PartnerRules.Rate(Today, Today, 4000, 1, Today); // один день — можно (даты включительно)
        Assert.Throws<ValidationException>(() => PartnerRules.Rate(Today.AddDays(5), Today.AddDays(4), 4000, 1, Today)); // конец раньше начала
        Assert.Throws<ValidationException>(() => PartnerRules.Rate(Today.AddDays(-10), Today.AddDays(-1), 4000, 1, Today)); // целиком в прошлом
        Assert.Throws<ValidationException>(() => PartnerRules.Rate(Today, Today.AddYears(4), 4000, 1, Today));
        Assert.Throws<ValidationException>(() => PartnerRules.Rate(Today, Today.AddDays(3), 0, 1, Today));
        Assert.Throws<ValidationException>(() => PartnerRules.Rate(Today, Today.AddDays(3), 4000, 0, Today));
        Assert.Throws<ValidationException>(() => PartnerRules.Rate(Today, Today.AddDays(3), 4000, 31, Today));
    }

    [Fact]
    public void Block_validation()
    {
        PartnerRules.Block(Today, Today.AddDays(1), Today);
        PartnerRules.Block(Today.AddDays(10), Today.AddDays(20), Today);
        Assert.Throws<ValidationException>(() => PartnerRules.Block(Today.AddDays(-1), Today.AddDays(2), Today)); // начало в прошлом
        Assert.Throws<ValidationException>(() => PartnerRules.Block(Today.AddDays(5), Today.AddDays(5), Today)); // пустой период
        Assert.Throws<ValidationException>(() => PartnerRules.Block(Today, Today.AddDays(400), Today)); // длиннее года
        Assert.Throws<ValidationException>(() => PartnerRules.Block(Today.AddYears(3), Today.AddYears(3).AddDays(2), Today)); // слишком далеко
    }

    [Fact]
    public void Service_scope_and_max_people()
    {
        PartnerRules.ServiceScope(Guid.NewGuid(), null);
        PartnerRules.ServiceScope(null, Guid.NewGuid());
        Assert.Throws<ValidationException>(() => PartnerRules.ServiceScope(null, null));

        Assert.Null(PartnerRules.MaxPeople(null));
        Assert.Equal(10, PartnerRules.MaxPeople(10));
        Assert.Throws<ValidationException>(() => PartnerRules.MaxPeople(0));
        Assert.Throws<ValidationException>(() => PartnerRules.MaxPeople(101));
    }

    [Fact]
    public void Reason_is_trimmed_and_limited()
    {
        Assert.Null(PartnerRules.Reason(null));
        Assert.Null(PartnerRules.Reason("  "));
        Assert.Equal("ремонт", PartnerRules.Reason(" ремонт "));
        Assert.Throws<ValidationException>(() => PartnerRules.Reason(new string('x', 201)));
    }
}
