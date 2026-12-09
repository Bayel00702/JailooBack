using Jailoo.Application.Availability;

namespace Jailoo.Application.Common;

public static class StayValidator
{
    public const int MaxNights = 30;

    public static DatePeriod Validate(DateOnly? checkIn, DateOnly? checkOut, int adults, int children, DateOnly today)
    {
        if (checkIn is null || checkOut is null || checkOut <= checkIn || checkIn < today)
            throw new ValidationException("dates_invalid", "checkIn");
        if (checkOut.Value.DayNumber - checkIn.Value.DayNumber > MaxNights)
            throw new ValidationException("stay_too_long", "checkOut");
        if (adults is < 1 or > 20 || children is < 0 or > 20)
            throw new ValidationException("guests_invalid", "adults");
        return new DatePeriod(checkIn.Value, checkOut.Value);
    }
}
