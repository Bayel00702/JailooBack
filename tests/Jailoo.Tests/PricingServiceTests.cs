using Jailoo.Application.Pricing;
using Jailoo.Domain.Enums;
using Xunit;

namespace Jailoo.Tests;

public class PricingServiceTests
{
    private static readonly Guid P = Guid.NewGuid();
    private static readonly DateOnly Today = new(2027, 5, 1);
    private static readonly DateOnly In = new(2027, 6, 12), Out = new(2027, 6, 14);
    private static readonly CommissionPolicy Std = new(1000);

    private static UnitSelection Yurta(params RateInfo[] rates) => new(Guid.NewGuid(), P, 3500, rates, Std);
    private static ServiceSelection Svc(int price, PriceUnit pu, int? bp, int qty = 1) =>
        new(Guid.NewGuid(), P, price, pu, bp, Std, qty);

    private static PricingRequest Req(UnitSelection[] u, ServiceSelection[] s,
        PaymentMode mode = PaymentMode.Deposit, int promo = 0, DateOnly? to = null, CommissionPolicy? _ = null) =>
        new(In, to ?? Out, 2, 0, u, s, mode, Today, promo);

    private readonly PricingService _sut = new();

    [Fact]
    public void Spec_example_15400_total_1798_online()
    {
        var q = _sut.Calculate(Req(
            [Yurta()],
            [Svc(1200, PriceUnit.PerPerson, 1200), Svc(3000, PriceUnit.PerGroup, 1500), Svc(1500, PriceUnit.PerItem, 1200, qty: 2)]));

        Assert.Equal(15400, q.Subtotal);
        Assert.Equal(15400, q.Total);
        Assert.Equal(1798, q.CommissionTotal);
        Assert.Equal(1798, q.AmountDueOnline);
        Assert.Equal(15400 - 1798, q.OnSiteByPartner[P]);
    }

    [Fact]
    public void Seasonal_rate_applies_to_part_of_period()
    {
        // 12 июня — базовая 3500, 13 июня — тариф 5000
        var u = Yurta(new RateInfo(new(2027, 6, 13), new(2027, 6, 30), 5000));
        var q = _sut.Calculate(Req([u], []));
        Assert.Equal(8500, q.Subtotal);
    }

    [Fact]
    public void Intro_rate_applies_until_date_then_normal()
    {
        var intro = new CommissionPolicy(1000, 500, new(2027, 6, 30));
        var u = new UnitSelection(Guid.NewGuid(), P, 3500, [], intro);
        Assert.Equal(350, _sut.Calculate(Req([u], [])).CommissionTotal);     // 5% от 7000

        var expired = new CommissionPolicy(1000, 500, new(2027, 4, 30));      // intro уже закончился
        var u2 = u with { Policy = expired };
        Assert.Equal(700, _sut.Calculate(Req([u2], [])).CommissionTotal);    // 10%
    }

    [Fact]
    public void Promo_discount_rounds_down_and_reduces_online_payment()
    {
        var q = _sut.Calculate(Req([Yurta()], [], promo: 5)); // subtotal 7000 -> -350
        Assert.Equal(350, q.Discount);
        Assert.Equal(6650, q.Total);
        Assert.Equal(350, q.AmountDueOnline); // 700 - 350

        var odd = _sut.Calculate(Req([], [Svc(999, PriceUnit.PerGroup, 1000)], promo: 5)); // 49.95 -> 49
        Assert.Equal(49, odd.Discount);
    }

    [Fact]
    public void Deposit_never_below_zero()
    {
        var q = _sut.Calculate(Req([], [Svc(1000, PriceUnit.PerGroup, 100)], promo: 50)); // комиссия 100, скидка 500
        Assert.Equal(0, q.AmountDueOnline);
    }

    [Fact]
    public void Full_mode_charges_total()
    {
        var q = _sut.Calculate(Req([Yurta()], [], PaymentMode.Full));
        Assert.Equal(7000, q.AmountDueOnline);
    }

    [Theory]
    [InlineData(PriceUnit.PerPerson, 1, 2000)]      // 1000 × 2 гостя
    [InlineData(PriceUnit.PerPersonDay, 1, 4000)]   // 1000 × 2 гостя × 2 дня
    [InlineData(PriceUnit.PerGroup, 1, 1000)]
    [InlineData(PriceUnit.PerItem, 3, 3000)]
    public void All_price_units(PriceUnit pu, int qty, int expected)
    {
        var q = _sut.Calculate(Req([], [Svc(1000, pu, null, qty)]));
        Assert.Equal(expected, q.Subtotal);
    }

    [Fact]
    public void Service_rate_overrides_partner_rate()
    {
        var q = _sut.Calculate(Req([], [Svc(1000, PriceUnit.PerGroup, 1500)]));
        Assert.Equal(150, q.CommissionTotal);
    }

    [Fact]
    public void Invalid_dates_throw() =>
        Assert.Throws<ArgumentException>(() => _sut.Calculate(Req([Yurta()], [], to: In)));
}
