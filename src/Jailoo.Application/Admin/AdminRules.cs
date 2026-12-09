using System.Text.RegularExpressions;
using Jailoo.Application.Common;
using Jailoo.Domain.Enums;

namespace Jailoo.Application.Admin;

/// <summary>Чистые правила админ-кабинета (без БД).</summary>
public static class AdminRules
{
    private static readonly Regex PromoRx = new("^[A-Z0-9_-]{3,32}$", RegexOptions.Compiled);

    /// <summary>Код приводится к верхнему регистру: именно так его ищет расчёт корзины.</summary>
    public static string PromoCode(string? code)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (!PromoRx.IsMatch(c)) throw new ValidationException("promo_code_invalid", "code");
        return c;
    }

    public static int PromoPercent(int percent)
    {
        if (percent is < 1 or > 50) throw new ValidationException("promo_percent_invalid", "discountPercent");
        return percent;
    }

    public static int PromoUses(int uses)
    {
        if (uses is < 1 or > 100_000) throw new ValidationException("promo_uses_invalid", "maxUses");
        return uses;
    }

    public static DateTimeOffset? PromoExpiry(DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        if (expiresAt is { } e && e <= now) throw new ValidationException("promo_expires_invalid", "expiresAt");
        return expiresAt;
    }

    /// <summary>Комиссия в базисных пунктах: 0–3000 (как ограничение в БД).</summary>
    public static int Commission(int bp, string field = "commissionRateBp")
    {
        if (bp is < 0 or > 3000) throw new ValidationException("commission_invalid", field);
        return bp;
    }

    /// <summary>Льготная ставка требует даты окончания не раньше сегодняшнего дня.</summary>
    public static void Intro(int rateBp, DateOnly? until, DateOnly today)
    {
        Commission(rateBp, "introRateBp");
        if (until is null || until < today) throw new ValidationException("intro_invalid", "introUntil");
    }

    /// <summary>Выплаты нужны только при полной онлайн-оплате: при депозите хозяин берёт остаток с гостя сам.</summary>
    public static bool PayoutApplies(PaymentMode mode) => mode == PaymentMode.Full;

    /// <summary>Выплата хозяину = сумма позиций минус комиссия.</summary>
    public static int PayoutAmount(IEnumerable<(int LineTotal, int Commission)> lines) =>
        Math.Max(0, lines.Sum(l => l.LineTotal - l.Commission));

    public static bool CanTransitionPayout(PayoutStatus from, PayoutStatus to) => (from, to) switch
    {
        (PayoutStatus.Planned, PayoutStatus.Sent) => true,
        (PayoutStatus.Planned, PayoutStatus.Failed) => true,
        (PayoutStatus.Failed, PayoutStatus.Planned) => true,
        (PayoutStatus.Failed, PayoutStatus.Sent) => true,
        _ => false,
    };

    /// <summary>Экранирует символы шаблона LIKE, чтобы поиск «50%» не превращался в маску.</summary>
    public static string LikePattern(string input)
    {
        var s = input.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        return $"%{s}%";
    }

    public static (DateOnly From, DateOnly To) ReportPeriod(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? today;
        var start = from ?? end.AddDays(-30);
        if (end < start || end.DayNumber - start.DayNumber > 366) throw new ValidationException("dates_invalid", "to");
        return (start, end);
    }
}
