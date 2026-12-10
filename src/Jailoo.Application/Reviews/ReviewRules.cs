using System.Security.Cryptography;
using Jailoo.Application.Common;
using Jailoo.Domain.Enums;

namespace Jailoo.Application.Reviews;

/// <summary>Чистые правила отзывов и награды (без БД).</summary>
public static class ReviewRules
{
    /// <summary>Скидка на следующую бронь за отзыв.</summary>
    public const int RewardPercent = 5;
    public const int RewardValidDays = 180;
    public const int MaxTextLength = 2000;

    // Без похожих символов (0/O, 1/I), чтобы код легко диктовать и вводить.
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static int Rating(int rating)
    {
        if (rating is < 1 or > 5) throw new ValidationException("review_rating_invalid", "rating");
        return rating;
    }

    /// <summary>Убирает управляющие символы (кроме переноса строки и табуляции) и пробелы по краям.</summary>
    public static string Text(string? text)
    {
        var cleaned = new string((text ?? "").Where(c => !char.IsControl(c) || c is '\n' or '\r' or '\t').ToArray()).Trim();
        if (cleaned.Length > MaxTextLength) throw new ValidationException("review_text_invalid", "text");
        return cleaned;
    }

    /// <summary>Отзыв можно оставить только по завершённой брони.</summary>
    public static bool CanReview(BookingStatus status) => status == BookingStatus.Completed;

    /// <summary>Модератор выставляет approved или hidden. На pending и в тот же статус вернуть нельзя.</summary>
    public static bool CanModerate(ReviewStatus from, ReviewStatus to) => to != ReviewStatus.Pending && from != to;

    /// <summary>Личный промокод вида THX-XXXXXXXX (подходит под правила AdminRules.PromoCode).</summary>
    public static string NewPromoCode()
    {
        Span<char> suffix = stackalloc char[8];
        for (var i = 0; i < suffix.Length; i++) suffix[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return "THX-" + new string(suffix);
    }

    /// <summary>Публично показываем только имя без фамилии.</summary>
    public static string DisplayName(string? name, string lang)
    {
        var first = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (string.IsNullOrEmpty(first)) return lang == "ky" ? "Конок" : "Гость";
        return first.Length > 30 ? first[..30] : first;
    }
}
