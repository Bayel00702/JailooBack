using Jailoo.Domain.Common;
using Jailoo.Domain.Enums;

namespace Jailoo.Application.Pricing;

/// <summary>Чистый расчёт цены/комиссии/предоплаты (ТЗ, раздел 7). Без обращений к БД.</summary>
public class PricingService
{
    public Quote Calculate(PricingRequest r)
    {
        if (r.CheckOut <= r.CheckIn) throw new ArgumentException("check_out must be after check_in");
        if (r.Adults < 1 || r.Children < 0) throw new ArgumentException("invalid guests");
        if (r.PromoPercent is < 0 or > 100) throw new ArgumentException("invalid promo percent");

        var nights = r.CheckOut.DayNumber - r.CheckIn.DayNumber;
        var guests = r.Adults + r.Children;
        var lines = new List<PricedLine>();

        foreach (var u in r.Units)
        {
            var total = StayPrice(u.BasePrice, u.Rates, r.CheckIn, r.CheckOut);
            var rate = u.Policy.Effective(null, r.Today);
            // Для юнита: Quantity = 1, UnitPrice = сумма за весь период (цена ночи может меняться по сезонам).
            lines.Add(new PricedLine(BookingItemKind.Unit, u.UnitId, null, u.PartnerId,
                r.CheckIn, r.CheckOut, 1, total, total, rate, Money.Commission(total, rate)));
        }

        foreach (var s in r.Services)
        {
            // «За человека» считаем по людям этой услуги, а не по всем гостям брони (если их указали).
            var people = s.Details?.People ?? guests;
            var total = s.PriceUnit switch
            {
                PriceUnit.PerPerson => s.Price * people,
                PriceUnit.PerPersonDay => s.Price * people * Math.Max(1, nights),
                PriceUnit.PerGroup => s.Price,
                PriceUnit.PerItem or PriceUnit.PerHour => s.Price * s.Quantity,
                _ => throw new ArgumentOutOfRangeException(nameof(s.PriceUnit))
            };
            var rate = s.Policy.Effective(s.ServiceRateBp, r.Today);
            var day = s.Details?.Date ?? r.CheckIn;
            lines.Add(new PricedLine(BookingItemKind.Service, null, s.ServiceId, s.PartnerId,
                day, day.AddDays(1), s.Quantity, s.Price, total, rate, Money.Commission(total, rate), s.Details));
        }

        var subtotal = lines.Sum(l => l.LineTotal);
        var discount = (int)((long)subtotal * r.PromoPercent / 100); // округление вниз
        var total2 = subtotal - discount;
        var commission = lines.Sum(l => l.CommissionAmount);
        var due = r.PaymentMode == PaymentMode.Deposit ? Math.Max(0, commission - discount) : total2;

        // Остаток на месте по каждому партнёру: его линии минус комиссия (режим deposit).
        var onSite = lines.GroupBy(l => l.PartnerId)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.LineTotal - l.CommissionAmount));

        return new Quote(lines, subtotal, discount, total2, commission, due, r.PaymentMode, onSite);
    }

    /// <summary>Цена ночи: самый «поздний» по DateFrom тариф, покрывающий дату, иначе base_price.</summary>
    public static int NightPrice(int basePrice, IReadOnlyList<RateInfo> rates, DateOnly date) =>
        rates.Where(x => x.DateFrom <= date && date <= x.DateTo)
             .OrderByDescending(x => x.DateFrom)
             .Select(x => (int?)x.PricePerNight)
             .FirstOrDefault() ?? basePrice;

    /// <summary>Сумма за ночи периода [from, to).</summary>
    public static int StayPrice(int basePrice, IReadOnlyList<RateInfo> rates, DateOnly from, DateOnly to)
    {
        var total = 0;
        for (var d = from; d < to; d = d.AddDays(1)) total += NightPrice(basePrice, rates, d);
        return total;
    }

    internal static int NightPrice(UnitSelection u, DateOnly date) => NightPrice(u.BasePrice, u.Rates, date);
}
