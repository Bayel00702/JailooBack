using Jailoo.Application.Common;
using Jailoo.Application.Pricing;
using Jailoo.Domain.Common;
using Jailoo.Domain.Enums;
using Xunit;

namespace Jailoo.Tests;

public class CatalogHelpersTests
{
    private static readonly DateOnly Today = new(2027, 5, 1);

    [Theory]
    [InlineData(PropertyType.YurtCamp, "yurt_camp")]
    [InlineData(PropertyType.Aframe, "aframe")]
    public void Enum_to_snake(PropertyType t, string expected) => Assert.Equal(expected, t.ToSnake());

    [Fact]
    public void BookingStatus_snake_roundtrip()
    {
        Assert.Equal("pending_payment", BookingStatus.PendingPayment.ToSnake());
        Assert.True(EnumExtensions.TryParseSnake<BookingStatus>("pending_payment", out var s));
        Assert.Equal(BookingStatus.PendingPayment, s);
        Assert.False(EnumExtensions.TryParseSnake<BookingStatus>("nope", out _));
    }

    [Fact]
    public void Valid_stay_passes()
    {
        var p = StayValidator.Validate(new(2027, 6, 12), new(2027, 6, 14), 2, 0, Today);
        Assert.Equal(new DateOnly(2027, 6, 14), p.To);
    }

    [Theory]
    [InlineData(2027, 6, 14, 2027, 6, 12)]  // выезд раньше заезда
    [InlineData(2027, 6, 12, 2027, 6, 12)]  // 0 ночей
    [InlineData(2027, 4, 1, 2027, 4, 3)]    // заезд в прошлом
    public void Bad_dates_rejected(int y1, int m1, int d1, int y2, int m2, int d2)
    {
        var ex = Assert.Throws<ValidationException>(() =>
            StayValidator.Validate(new(y1, m1, d1), new(y2, m2, d2), 2, 0, Today));
        Assert.Equal("dates_invalid", ex.Code);
    }

    [Fact]
    public void Too_long_and_bad_guests_rejected()
    {
        Assert.Equal("stay_too_long", Assert.Throws<ValidationException>(() =>
            StayValidator.Validate(new(2027, 6, 1), new(2027, 7, 5), 2, 0, Today)).Code);
        Assert.Equal("guests_invalid", Assert.Throws<ValidationException>(() =>
            StayValidator.Validate(new(2027, 6, 1), new(2027, 6, 3), 0, 0, Today)).Code);
    }

    [Fact]
    public void Missing_dates_rejected() =>
        Assert.Throws<ValidationException>(() => StayValidator.Validate(null, null, 2, 0, Today));

    [Fact]
    public void StayPrice_uses_seasonal_rates()
    {
        RateInfo[] rates = [new(new(2027, 6, 13), new(2027, 6, 30), 5000)];
        Assert.Equal(3500 + 5000, PricingService.StayPrice(3500, rates, new(2027, 6, 12), new(2027, 6, 14)));
    }

    [Fact]
    public void Messages_have_both_languages_and_fallback()
    {
        Assert.NotEqual(Messages.Get("unit_unavailable", "ru"), Messages.Get("unit_unavailable", "ky"));
        Assert.Equal("unknown_code", Messages.Get("unknown_code", "ru"));
        Assert.Equal("ky", L.Pick("ky", "ru", "ky"));
        Assert.Equal("ru", L.Pick("ky", "ru", ""));
    }
}
