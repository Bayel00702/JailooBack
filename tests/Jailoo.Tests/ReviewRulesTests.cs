using Jailoo.Application.Admin;
using Jailoo.Application.Common;
using Jailoo.Application.Reviews;
using Jailoo.Domain.Enums;
using Xunit;

namespace Jailoo.Tests;

public class ReviewRulesTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void Rating_ok(int r) => Assert.Equal(r, ReviewRules.Rating(r));

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-1)]
    public void Rating_rejected(int r) =>
        Assert.Equal("review_rating_invalid", Assert.Throws<ValidationException>(() => ReviewRules.Rating(r)).Code);

    [Fact]
    public void Text_is_trimmed_and_cleaned()
    {
        Assert.Equal("", ReviewRules.Text(null));
        Assert.Equal("Отлично", ReviewRules.Text("  Отлично  "));
        Assert.Equal("a\nb", ReviewRules.Text("a\nb\0\u0007"));
    }

    [Fact]
    public void Text_length_limit()
    {
        Assert.Equal(2000, ReviewRules.Text(new string('x', 2000)).Length);
        Assert.Equal("review_text_invalid",
            Assert.Throws<ValidationException>(() => ReviewRules.Text(new string('x', 2001))).Code);
    }

    [Theory]
    [InlineData(BookingStatus.Completed, true)]
    [InlineData(BookingStatus.Paid, false)]
    [InlineData(BookingStatus.Confirmed, false)]
    [InlineData(BookingStatus.Cancelled, false)]
    [InlineData(BookingStatus.Refunded, false)]
    [InlineData(BookingStatus.PendingPayment, false)]
    public void Only_completed_bookings_can_be_reviewed(BookingStatus s, bool ok) =>
        Assert.Equal(ok, ReviewRules.CanReview(s));

    [Theory]
    [InlineData(ReviewStatus.Pending, ReviewStatus.Approved, true)]
    [InlineData(ReviewStatus.Pending, ReviewStatus.Hidden, true)]
    [InlineData(ReviewStatus.Approved, ReviewStatus.Hidden, true)]
    [InlineData(ReviewStatus.Hidden, ReviewStatus.Approved, true)]
    [InlineData(ReviewStatus.Approved, ReviewStatus.Approved, false)]
    [InlineData(ReviewStatus.Approved, ReviewStatus.Pending, false)]
    public void Moderation_transitions(ReviewStatus from, ReviewStatus to, bool ok) =>
        Assert.Equal(ok, ReviewRules.CanModerate(from, to));

    [Fact]
    public void Reward_is_five_percent_for_half_a_year()
    {
        Assert.Equal(5, ReviewRules.RewardPercent);
        Assert.Equal(180, ReviewRules.RewardValidDays);
    }

    [Fact]
    public void Promo_codes_are_unique_looking_and_valid_for_the_admin_rules()
    {
        var seen = new HashSet<string>();
        for (var i = 0; i < 500; i++)
        {
            var code = ReviewRules.NewPromoCode();
            Assert.StartsWith("THX-", code);
            Assert.Equal(12, code.Length);
            Assert.Equal(code, AdminRules.PromoCode(code)); // проходит ту же проверку, что и промокоды админа
            Assert.DoesNotContain('O', code[4..]);
            Assert.DoesNotContain('0', code[4..]);
            Assert.DoesNotContain('I', code[4..]);
            Assert.DoesNotContain('1', code[4..]);
            seen.Add(code);
        }
        Assert.True(seen.Count > 495);
    }

    [Theory]
    [InlineData("Айбек Асанов", "ru", "Айбек")]
    [InlineData("  Мария ", "ru", "Мария")]
    [InlineData("", "ru", "Гость")]
    [InlineData(null, "ky", "Конок")]
    public void Public_name_is_first_name_only(string? name, string lang, string expected) =>
        Assert.Equal(expected, ReviewRules.DisplayName(name, lang));

    [Fact]
    public void Very_long_name_is_cut()
    {
        Assert.Equal(30, ReviewRules.DisplayName(new string('Я', 80), "ru").Length);
    }
}
