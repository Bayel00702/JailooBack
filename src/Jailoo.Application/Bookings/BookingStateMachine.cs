using Jailoo.Application.Common;
using Jailoo.Domain.Enums;

namespace Jailoo.Application.Bookings;

/// <summary>
/// Допустимые переходы статусов брони. ВНИМАНИЕ: составлено по тексту ТЗ (раздел 5), схема там была картинкой —
/// сверьте с ней. Любой другой переход -> 409.
/// </summary>
public static class BookingStateMachine
{
    private static readonly Dictionary<BookingStatus, BookingStatus[]> Allowed = new()
    {
        [BookingStatus.PendingPayment] = [BookingStatus.Paid, BookingStatus.Expired, BookingStatus.Cancelled],
        [BookingStatus.Paid] = [BookingStatus.Confirmed, BookingStatus.Rejected, BookingStatus.Cancelled],
        [BookingStatus.Confirmed] = [BookingStatus.Completed, BookingStatus.Cancelled],
        // Оплата пришла после истечения удержания: восстановить, если даты свободны, иначе — возврат.
        [BookingStatus.Expired] = [BookingStatus.Paid, BookingStatus.Refunded],
        // Партнёр отказал: админ подбирает замену (снова paid) или делает возврат.
        [BookingStatus.Rejected] = [BookingStatus.Paid, BookingStatus.Refunded],
        [BookingStatus.Cancelled] = [BookingStatus.Refunded],
        [BookingStatus.Completed] = [],
        [BookingStatus.Refunded] = [],
    };

    public static bool CanTransition(BookingStatus from, BookingStatus to) =>
        Allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    public static void Ensure(BookingStatus from, BookingStatus to)
    {
        if (!CanTransition(from, to)) throw new ConflictException("invalid_transition");
    }

    /// <summary>Статусы, в которых бронь занимает даты (is_active у строк booking_items).</summary>
    public static bool HoldsDates(this BookingStatus s) =>
        s is BookingStatus.PendingPayment or BookingStatus.Paid or BookingStatus.Confirmed or BookingStatus.Completed;
}

public static class CancellationPolicy
{
    /// <summary>
    /// Отмена за cancellationDays и более дней до заезда — возврат всей онлайн-оплаты, позже — 0.
    /// (Граница: ровно за N дней — ещё полный возврат.)
    /// </summary>
    public static int Refund(int onlinePaid, DateOnly checkIn, DateOnly today, int cancellationDays) =>
        checkIn.DayNumber - today.DayNumber >= cancellationDays ? onlinePaid : 0;
}
