using Jailoo.Application.Availability;
using Jailoo.Application.Catalog;
using Jailoo.Application.Common;
using Jailoo.Application.Pricing;
using Jailoo.Domain.Common;
using Jailoo.Domain.Entities;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jailoo.Infrastructure.Services;

/// <summary>Режим оплаты из конфига (PAYMENT_MODE / Payment:Mode): deposit | full.</summary>
public record PaymentSettings(PaymentMode Mode);

/// <summary>Результат серверного пересчёта корзины — всё, что нужно и для ответа quote, и для создания брони.</summary>
public record QuoteComputation(
    DatePeriod Stay, int Nights, Quote Pricing, PaymentMode Mode, Guid? PromoCodeId,
    IReadOnlyDictionary<Guid, UnitState> States,
    IReadOnlyDictionary<Guid, Service> Services,
    IReadOnlyDictionary<Guid, Partner> Partners);

/// <summary>POST /cart/quote: проверяет выбор туриста и пересчитывает всё на сервере. Ничего не сохраняет.</summary>
public class QuoteService(
    AppDbContext db, IAvailabilityService availability, PricingService pricing, PaymentSettings settings) : IQuoteService
{
    public async Task<QuoteDto> QuoteAsync(QuoteRequest req, string lang, Guid? userId, CancellationToken ct) =>
        ToDto(await ComputeAsync(req, userId, ct), lang);

    public async Task<QuoteComputation> ComputeAsync(QuoteRequest req, Guid? userId, CancellationToken ct)
    {
        var today = Clock.Today;
        var stay = StayValidator.Validate(req.CheckIn, req.CheckOut, req.Adults, req.Children, today);
        var nights = stay.To.DayNumber - stay.From.DayNumber;
        var guests = req.Adults + req.Children;

        // --- юниты ---
        var unitIds = req.UnitIds.Distinct().ToList();
        if (unitIds.Count is 0 or > 10) throw new ValidationException("units_invalid", "unitIds");

        var states = await availability.LoadUnitStatesAsync(unitIds, stay, ct);
        if (states.Count != unitIds.Count) throw new NotFoundException();

        foreach (var id in unitIds)
        {
            // Вместимость проверяем суммарно (гости могут жить в нескольких юнитах), поэтому тут 1 взрослый.
            var r = AvailabilityRules.Check(states[id].Input, stay, 1, 0);
            if (r != AvailabilityResult.Available)
                throw new ConflictException(r == AvailabilityResult.MinNights ? "min_nights" : "unit_unavailable");
        }
        var capAdults = unitIds.Sum(id => states[id].Input.CapacityAdults);
        var capTotal = unitIds.Sum(id => states[id].Input.CapacityAdults + states[id].Input.CapacityChildren);
        if (req.Adults > capAdults || guests > capTotal) throw new ValidationException("capacity", "adults");

        // --- услуги: каждая строка запроса — отдельная позиция (трансфер «туда» и «обратно» — две строки) ---
        if (req.Services.Count > ServiceBookingRules.MaxServiceLines) throw new ValidationException("services_limit", "services");
        var serviceIds = req.Services.Select(s => s.ServiceId).Distinct().ToList();

        var services = new List<Service>();
        if (serviceIds.Count > 0)
            services = await db.Services.AsNoTracking().Where(s => serviceIds.Contains(s.Id) && s.IsActive).ToListAsync(ct);
        if (services.Count != serviceIds.Count) throw new ValidationException("service_invalid", "services");

        var locationIds = states.Values.Select(s => s.LocationId).ToHashSet();
        var propertyIds = states.Values.Select(s => s.PropertyId).ToHashSet();
        foreach (var s in services)
        {
            var inScope = (s.LocationId is { } l && locationIds.Contains(l)) || (s.PropertyId is { } p && propertyIds.Contains(p));
            if (!inScope) throw new ValidationException("service_invalid", "services");
        }
        var serviceById = services.ToDictionary(s => s.Id);

        var checkedLines = req.Services.Select(item =>
        {
            var svc = serviceById[item.ServiceId];
            var res = ServiceBookingRules.Validate(
                new ServiceLineInput(svc.Kind, svc.PriceUnit, svc.MaxPeople, item.Quantity, item.Date,
                    item.Time, item.MeetingPoint, item.Direction, item.People),
                stay.From, stay.To, guests);
            return (Service: svc, Checked: res);
        }).ToList();

        // --- партнёры и комиссии ---
        var partnerIds = states.Values.Select(s => s.PartnerId).Concat(services.Select(s => s.PartnerId)).Distinct().ToList();
        var partners = await db.Partners.AsNoTracking().Where(p => partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        if (partners.Count != partnerIds.Count || partners.Values.Any(p => p.Status != PartnerStatus.Active))
            throw new ValidationException("service_invalid", "services");

        CommissionPolicy Policy(Guid partnerId)
        {
            var p = partners[partnerId];
            return new CommissionPolicy(p.CommissionRateBp, p.IntroRateBp, p.IntroUntil);
        }

        var unitSelections = unitIds.Select(id =>
        {
            var st = states[id];
            return new UnitSelection(st.UnitId, st.PartnerId, st.BasePrice, st.Input.Rates, Policy(st.PartnerId));
        }).ToList();

        var serviceSelections = checkedLines.Select(x => new ServiceSelection(
            x.Service.Id, x.Service.PartnerId, x.Service.Price, x.Service.PriceUnit, x.Service.CommissionRateBp,
            Policy(x.Service.PartnerId), x.Checked.Quantity, x.Checked.Details)).ToList();

        // --- промокод ---
        var (promoPercent, promoId) = await ResolvePromoAsync(req.PromoCode, userId, ct);

        var q = pricing.Calculate(new PricingRequest(
            stay.From, stay.To, req.Adults, req.Children, unitSelections, serviceSelections,
            settings.Mode, today, promoPercent));

        return new QuoteComputation(stay, nights, q, settings.Mode, promoId, states,
            services.ToDictionary(s => s.Id), partners);
    }

    private static QuoteDto ToDto(QuoteComputation c, string lang)
    {
        var q = c.Pricing;
        var lines = q.Lines.Select(l =>
        {
            string name;
            if (l.Kind == BookingItemKind.Unit)
            {
                var st = c.States[l.UnitId!.Value];
                name = $"{L.Pick(lang, st.PropertyNameRu, st.PropertyNameKy)} — {L.Pick(lang, st.UnitNameRu, st.UnitNameKy)}";
            }
            else
            {
                var s = c.Services[l.ServiceId!.Value];
                name = L.Pick(lang, s.NameRu, s.NameKy);
            }
            return new QuoteLineDto(l.Kind.ToSnake(), l.UnitId, l.ServiceId, name, l.DateFrom, l.DateTo,
                l.Quantity, l.UnitPrice, l.LineTotal, l.CommissionRateBp, l.CommissionAmount,
                l.Details?.Time?.ToString("HH:mm"), l.Details?.MeetingPoint, l.Details?.Direction?.ToSnake(), l.Details?.People);
        }).ToList();

        var partnerRows = q.OnSiteByPartner.Select(kv => new QuotePartnerDto(
            kv.Key, c.Partners[kv.Key].DisplayName, c.Mode == PaymentMode.Deposit ? kv.Value : 0)).ToList();

        return new QuoteDto(c.Stay.From, c.Stay.To, c.Nights, lines, q.Subtotal, q.Discount, q.Total,
            q.CommissionTotal, q.AmountDueOnline, q.Total - q.AmountDueOnline, c.Mode.ToSnake(), partnerRows);
    }

    private async Task<(int Percent, Guid? Id)> ResolvePromoAsync(string? code, Guid? userId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code)) return (0, null);
        var c = code.Trim().ToUpperInvariant();
        var p = await db.PromoCodes.AsNoTracking().FirstOrDefaultAsync(x => x.Code == c, ct);
        var now = DateTimeOffset.UtcNow;
        if (p is null || p.UsedCount >= p.MaxUses
            || (p.ExpiresAt is { } e && e <= now)
            || (p.UserId is { } owner && owner != userId))
            throw new ValidationException("promo_invalid", "promoCode");
        return (p.DiscountPercent, p.Id);
    }
}
