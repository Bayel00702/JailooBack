using System.Globalization;
using Jailoo.Application.Common;
using Jailoo.Domain.Common;
using Jailoo.Domain.Enums;

namespace Jailoo.Application.Pricing;

/// <summary>Что прислал гость по одной строке услуги (до проверки).</summary>
public record ServiceLineInput(
    ServiceKind Kind, PriceUnit Unit, int? MaxPeople, int Quantity,
    DateOnly? Date, string? Time, string? MeetingPoint, string? Direction, int? People);

/// <summary>Результат проверки: Quantity уже приведён к допустимому для единицы цены.</summary>
public record ServiceLineChecked(int Quantity, ServiceDetails Details);

/// <summary>
/// Чистая проверка деталей услуги в корзине (без БД). Ошибки — ValidationException с кодом из Messages.
/// Дата — в пределах проживания включительно (день заезда и день выезда допустимы).
/// </summary>
public static class ServiceBookingRules
{
    public const int MaxMeetingPointLength = 200;
    public const int MaxServiceLines = 30;
    public const int MaxQuantity = 100;

    public static bool NeedsTime(ServiceKind k) => k is ServiceKind.Transfer or ServiceKind.Tour or ServiceKind.Horse;
    public static bool QuantityMatters(PriceUnit u) => u is PriceUnit.PerItem or PriceUnit.PerHour;

    public static ServiceLineChecked Validate(ServiceLineInput i, DateOnly checkIn, DateOnly checkOut, int guests)
    {
        // количество
        if (i.Quantity is < 1 or > MaxQuantity) throw new ValidationException("quantity_invalid", "services");
        var quantity = QuantityMatters(i.Unit) ? i.Quantity : 1;

        // дата
        if (i.Date is not { } date) throw new ValidationException("service_date_required", "services");
        if (date < checkIn || date > checkOut) throw new ValidationException("service_date_out_of_stay", "services");

        // время
        TimeOnly? time = null;
        if (!string.IsNullOrWhiteSpace(i.Time))
        {
            if (!TimeOnly.TryParseExact(i.Time.Trim(), ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var t))
                throw new ValidationException("service_time_invalid", "services");
            time = new TimeOnly(t.Hour, t.Minute);
        }
        else if (NeedsTime(i.Kind)) throw new ValidationException("service_time_required", "services");

        // место встречи
        var point = Clean(i.MeetingPoint);
        if (point is { Length: > MaxMeetingPointLength }) throw new ValidationException("meeting_point_too_long", "services");
        if (i.Kind == ServiceKind.Transfer && point is null) throw new ValidationException("meeting_point_required", "services");

        // направление — только для трансфера
        TransferDirection? direction = null;
        if (i.Kind == ServiceKind.Transfer)
        {
            if (string.IsNullOrWhiteSpace(i.Direction)) throw new ValidationException("direction_required", "services");
            if (!EnumExtensions.TryParseSnake<TransferDirection>(i.Direction, out var d))
                throw new ValidationException("direction_invalid", "services");
            direction = d;
        }
        else if (!string.IsNullOrWhiteSpace(i.Direction))
            throw new ValidationException("direction_invalid", "services");

        // люди
        var people = i.People ?? guests;
        if (people < 1 || people > guests) throw new ValidationException("service_people_invalid", "services");
        if (i.MaxPeople is { } max && people > max) throw new ValidationException("service_max_people", "services");

        return new ServiceLineChecked(quantity, new ServiceDetails(date, time, point, direction, people));
    }

    /// <summary>Обрезает пробелы, убирает управляющие символы и схлопывает переводы строк; пустое → null.</summary>
    public static string? Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var chars = s.Where(c => !char.IsControl(c) || c == ' ').ToArray();
        var r = new string(chars).Trim();
        return r.Length == 0 ? null : r;
    }
}
