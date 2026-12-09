using Jailoo.Application.Bookings;
using Jailoo.Application.Common;
using Jailoo.Domain.Enums;
using Xunit;

namespace Jailoo.Tests;

public class BookingRulesTests
{
    [Theory]
    [InlineData(BookingStatus.PendingPayment, BookingStatus.Paid)]
    [InlineData(BookingStatus.PendingPayment, BookingStatus.Expired)]
    [InlineData(BookingStatus.PendingPayment, BookingStatus.Cancelled)]
    [InlineData(BookingStatus.Paid, BookingStatus.Confirmed)]
    [InlineData(BookingStatus.Paid, BookingStatus.Rejected)]
    [InlineData(BookingStatus.Paid, BookingStatus.Cancelled)]
    [InlineData(BookingStatus.Confirmed, BookingStatus.Completed)]
    [InlineData(BookingStatus.Confirmed, BookingStatus.Cancelled)]
    [InlineData(BookingStatus.Expired, BookingStatus.Paid)]
    [InlineData(BookingStatus.Rejected, BookingStatus.Refunded)]
    [InlineData(BookingStatus.Cancelled, BookingStatus.Refunded)]
    public void Allowed_transitions_work(BookingStatus from, BookingStatus to) =>
        Assert.True(BookingStateMachine.CanTransition(from, to));

    [Theory]
    [InlineData(BookingStatus.Completed, BookingStatus.Paid)]       // пример из ТЗ
    [InlineData(BookingStatus.Completed, BookingStatus.Cancelled)]
    [InlineData(BookingStatus.PendingPayment, BookingStatus.Confirmed)]
    [InlineData(BookingStatus.PendingPayment, BookingStatus.Completed)]
    [InlineData(BookingStatus.Paid, BookingStatus.Completed)]
    [InlineData(BookingStatus.Refunded, BookingStatus.Paid)]
    [InlineData(BookingStatus.Cancelled, BookingStatus.Paid)]
    [InlineData(BookingStatus.Confirmed, BookingStatus.Rejected)]
    public void Forbidden_transitions_are_rejected(BookingStatus from, BookingStatus to)
    {
        Assert.False(BookingStateMachine.CanTransition(from, to));
        var ex = Assert.Throws<ConflictException>(() => BookingStateMachine.Ensure(from, to));
        Assert.Equal(409, ex.Status);
    }

    [Fact]
    public void No_status_transitions_to_itself()
    {
        foreach (var s in Enum.GetValues<BookingStatus>())
            Assert.False(BookingStateMachine.CanTransition(s, s));
    }

    [Theory]
    [InlineData(BookingStatus.PendingPayment, true)]
    [InlineData(BookingStatus.Paid, true)]
    [InlineData(BookingStatus.Confirmed, true)]
    [InlineData(BookingStatus.Completed, true)]
    [InlineData(BookingStatus.Expired, false)]
    [InlineData(BookingStatus.Cancelled, false)]
    [InlineData(BookingStatus.Rejected, false)]
    [InlineData(BookingStatus.Refunded, false)]
    public void Only_live_statuses_hold_dates(BookingStatus s, bool holds) =>
        Assert.Equal(holds, s.HoldsDates());

    [Theory]
    [InlineData(10, 1798)]  // за 10 дней при 7 днях правила — полный возврат
    [InlineData(7, 1798)]   // граница — ещё полный возврат
    [InlineData(6, 0)]
    [InlineData(0, 0)]
    public void Refund_depends_on_cancellation_days(int daysBefore, int expected)
    {
        var today = new DateOnly(2027, 6, 1);
        Assert.Equal(expected, CancellationPolicy.Refund(1798, today.AddDays(daysBefore), today, 7));
    }
}

public class PhoneNormalizerTests
{
    [Theory]
    [InlineData("+996 700 123 456", "+996700123456")]
    [InlineData("0700123456", "+996700123456")]
    [InlineData("700123456", "+996700123456")]
    [InlineData("996700123456", "+996700123456")]
    [InlineData("+996(700)123-456", "+996700123456")]
    [InlineData("+79161234567", "+79161234567")]
    public void Valid_numbers_are_normalized(string input, string expected)
    {
        Assert.True(PhoneNormalizer.TryNormalize(input, out var phone));
        Assert.Equal(expected, phone);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12345")]
    [InlineData("+99670012345")]      // не хватает цифры
    [InlineData("+9967001234567")]    // лишняя цифра
    public void Invalid_numbers_are_rejected(string? input) =>
        Assert.False(PhoneNormalizer.TryNormalize(input, out _));
}
