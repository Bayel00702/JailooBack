using Jailoo.Application.Admin;
using Jailoo.Application.Common;
using Jailoo.Domain.Enums;
using Xunit;

namespace Jailoo.Tests;

public class AdminRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(" summer10 ", "SUMMER10")]
    [InlineData("a-b_c", "A-B_C")]
    [InlineData("ABC", "ABC")]
    public void Promo_code_is_normalized(string input, string expected) =>
        Assert.Equal(expected, AdminRules.PromoCode(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("лето10")]
    [InlineData("with space")]
    [InlineData("a!b")]
    public void Promo_code_rejects_bad_values(string? input) =>
        Assert.Equal("promo_code_invalid", Assert.Throws<ValidationException>(() => AdminRules.PromoCode(input)).Code);

    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    public void Promo_percent_ok(int p) => Assert.Equal(p, AdminRules.PromoPercent(p));

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    [InlineData(-5)]
    public void Promo_percent_rejected(int p) =>
        Assert.Equal("promo_percent_invalid", Assert.Throws<ValidationException>(() => AdminRules.PromoPercent(p)).Code);

    [Theory]
    [InlineData(0)]
    [InlineData(100_001)]
    public void Promo_uses_rejected(int u) =>
        Assert.Equal("promo_uses_invalid", Assert.Throws<ValidationException>(() => AdminRules.PromoUses(u)).Code);

    [Fact]
    public void Promo_expiry_must_be_future()
    {
        Assert.Null(AdminRules.PromoExpiry(null, Now));
        Assert.Equal(Now.AddDays(1), AdminRules.PromoExpiry(Now.AddDays(1), Now));
        Assert.Throws<ValidationException>(() => AdminRules.PromoExpiry(Now, Now));
        Assert.Throws<ValidationException>(() => AdminRules.PromoExpiry(Now.AddDays(-1), Now));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(3000)]
    public void Commission_ok(int bp) => Assert.Equal(bp, AdminRules.Commission(bp));

    [Theory]
    [InlineData(-1)]
    [InlineData(3001)]
    public void Commission_rejected(int bp) =>
        Assert.Equal("commission_invalid", Assert.Throws<ValidationException>(() => AdminRules.Commission(bp)).Code);

    [Fact]
    public void Intro_rate_needs_future_date()
    {
        AdminRules.Intro(500, Today, Today);
        AdminRules.Intro(0, Today.AddDays(90), Today);
        Assert.Equal("intro_invalid", Assert.Throws<ValidationException>(() => AdminRules.Intro(500, null, Today)).Code);
        Assert.Equal("intro_invalid", Assert.Throws<ValidationException>(() => AdminRules.Intro(500, Today.AddDays(-1), Today)).Code);
        Assert.Equal("commission_invalid", Assert.Throws<ValidationException>(() => AdminRules.Intro(4000, Today.AddDays(5), Today)).Code);
    }

    [Fact]
    public void Payouts_only_for_full_online_payment()
    {
        Assert.True(AdminRules.PayoutApplies(PaymentMode.Full));
        Assert.False(AdminRules.PayoutApplies(PaymentMode.Deposit));
    }

    [Fact]
    public void Payout_amount_is_total_minus_commission()
    {
        Assert.Equal(9000 - 900 + 2000 - 200, AdminRules.PayoutAmount([(9000, 900), (2000, 200)]));
        Assert.Equal(0, AdminRules.PayoutAmount([]));
        Assert.Equal(0, AdminRules.PayoutAmount([(100, 500)]));
    }

    [Theory]
    [InlineData(PayoutStatus.Planned, PayoutStatus.Sent, true)]
    [InlineData(PayoutStatus.Planned, PayoutStatus.Failed, true)]
    [InlineData(PayoutStatus.Failed, PayoutStatus.Planned, true)]
    [InlineData(PayoutStatus.Failed, PayoutStatus.Sent, true)]
    [InlineData(PayoutStatus.Sent, PayoutStatus.Planned, false)]
    [InlineData(PayoutStatus.Sent, PayoutStatus.Failed, false)]
    [InlineData(PayoutStatus.Planned, PayoutStatus.Planned, false)]
    public void Payout_transitions(PayoutStatus from, PayoutStatus to, bool allowed) =>
        Assert.Equal(allowed, AdminRules.CanTransitionPayout(from, to));

    [Theory]
    [InlineData("50%", "%50\\%%")]
    [InlineData("a_b", "%a\\_b%")]
    [InlineData("  x ", "%x%")]
    public void Like_pattern_escapes_wildcards(string input, string expected) =>
        Assert.Equal(expected, AdminRules.LikePattern(input));

    [Fact]
    public void Report_period_defaults_and_limits()
    {
        var (f, t) = AdminRules.ReportPeriod(null, null, Today);
        Assert.Equal(Today, t);
        Assert.Equal(Today.AddDays(-30), f);

        var (f2, t2) = AdminRules.ReportPeriod(Today.AddDays(-5), Today.AddDays(-1), Today);
        Assert.Equal(Today.AddDays(-5), f2);
        Assert.Equal(Today.AddDays(-1), t2);

        Assert.Throws<ValidationException>(() => AdminRules.ReportPeriod(Today, Today.AddDays(-1), Today));
        Assert.Throws<ValidationException>(() => AdminRules.ReportPeriod(Today.AddDays(-400), Today, Today));
    }
}
