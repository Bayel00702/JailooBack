using Jailoo.Application.Common;
using Jailoo.Application.Notifications;
using Jailoo.Application.Pricing;
using Jailoo.Domain.Enums;
using Xunit;

namespace Jailoo.Tests;

public class ServiceBookingRulesTests
{
    private static readonly DateOnly In = new(2027, 7, 14);
    private static readonly DateOnly Out = new(2027, 7, 17);

    private static ServiceLineInput Transfer(
        DateOnly? date = null, string? time = "10:30", string? point = "Аэропорт Манас",
        string? dir = "arrival", int? people = 3) =>
        new(ServiceKind.Transfer, PriceUnit.PerGroup, 4, 1, date ?? In, time, point, dir, people);

    private static string Code(Action a) => Assert.Throws<ValidationException>(a).Code;

    [Fact]
    public void Valid_transfer_passes_and_is_normalized()
    {
        var r = ServiceBookingRules.Validate(Transfer(point: "  Аэропорт \t Манас  "), In, Out, 4);
        Assert.Equal(new TimeOnly(10, 30), r.Details.Time);
        Assert.Equal(TransferDirection.Arrival, r.Details.Direction);
        Assert.Equal(3, r.Details.People);
        Assert.Equal("Аэропорт  Манас", r.Details.MeetingPoint); // управляющие символы убраны
        Assert.Equal(1, r.Quantity);
    }

    [Fact]
    public void Date_may_be_checkin_and_checkout_day() 
    {
        ServiceBookingRules.Validate(Transfer(date: In), In, Out, 4);
        ServiceBookingRules.Validate(Transfer(date: Out, dir: "departure"), In, Out, 4);
    }

    [Fact]
    public void Date_outside_stay_is_rejected()
    {
        Assert.Equal("service_date_out_of_stay", Code(() => ServiceBookingRules.Validate(Transfer(date: In.AddDays(-1)), In, Out, 4)));
        Assert.Equal("service_date_out_of_stay", Code(() => ServiceBookingRules.Validate(Transfer(date: Out.AddDays(1)), In, Out, 4)));
    }

    [Fact]
    public void Date_is_required()
    {
        var i = Transfer() with { Date = null };
        Assert.Equal("service_date_required", Code(() => ServiceBookingRules.Validate(i, In, Out, 4)));
    }

    [Theory]
    [InlineData(ServiceKind.Transfer)]
    [InlineData(ServiceKind.Tour)]
    [InlineData(ServiceKind.Horse)]
    public void Time_is_required_for_timed_kinds(ServiceKind kind)
    {
        var i = new ServiceLineInput(kind, PriceUnit.PerPerson, null, 1, In, null, "точка", kind == ServiceKind.Transfer ? "arrival" : null, 2);
        Assert.Equal("service_time_required", Code(() => ServiceBookingRules.Validate(i, In, Out, 2)));
    }

    [Fact]
    public void Time_is_optional_for_meal()
    {
        var i = new ServiceLineInput(ServiceKind.Meal, PriceUnit.PerPerson, null, 1, In, null, null, null, null);
        var r = ServiceBookingRules.Validate(i, In, Out, 2);
        Assert.Null(r.Details.Time);
        Assert.Equal(2, r.Details.People); // по умолчанию — все гости
    }

    [Theory]
    [InlineData("25:00")]
    [InlineData("abc")]
    [InlineData("10:99")]
    public void Bad_time_is_rejected(string t) =>
        Assert.Equal("service_time_invalid", Code(() => ServiceBookingRules.Validate(Transfer(time: t), In, Out, 4)));

    [Fact]
    public void Transfer_needs_meeting_point_and_direction()
    {
        Assert.Equal("meeting_point_required", Code(() => ServiceBookingRules.Validate(Transfer(point: "  "), In, Out, 4)));
        Assert.Equal("direction_required", Code(() => ServiceBookingRules.Validate(Transfer(dir: null), In, Out, 4)));
        Assert.Equal("direction_invalid", Code(() => ServiceBookingRules.Validate(Transfer(dir: "sideways"), In, Out, 4)));
    }

    [Fact]
    public void Direction_is_forbidden_for_non_transfer()
    {
        var i = new ServiceLineInput(ServiceKind.Meal, PriceUnit.PerPerson, null, 1, In, null, null, "arrival", null);
        Assert.Equal("direction_invalid", Code(() => ServiceBookingRules.Validate(i, In, Out, 2)));
    }

    [Fact]
    public void Meeting_point_length_is_limited()
    {
        var longPoint = new string('а', ServiceBookingRules.MaxMeetingPointLength + 1);
        Assert.Equal("meeting_point_too_long", Code(() => ServiceBookingRules.Validate(Transfer(point: longPoint), In, Out, 4)));
        ServiceBookingRules.Validate(Transfer(point: new string('а', ServiceBookingRules.MaxMeetingPointLength)), In, Out, 4);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(5)] // больше гостей брони
    public void People_must_be_between_one_and_guests(int people) =>
        Assert.Equal("service_people_invalid", Code(() => ServiceBookingRules.Validate(Transfer(people: people), In, Out, 4)));

    [Fact]
    public void People_over_service_max_is_rejected()
    {
        var i = Transfer(people: 4) with { MaxPeople = 3 };
        Assert.Equal("service_max_people", Code(() => ServiceBookingRules.Validate(i, In, Out, 6)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Quantity_is_limited(int q) =>
        Assert.Equal("quantity_invalid", Code(() => ServiceBookingRules.Validate(Transfer() with { Quantity = q }, In, Out, 4)));

    [Fact]
    public void Quantity_is_ignored_for_per_person_and_kept_for_per_hour()
    {
        var pp = Transfer() with { Unit = PriceUnit.PerPerson, Quantity = 7 };
        Assert.Equal(1, ServiceBookingRules.Validate(pp, In, Out, 4).Quantity);
        var ph = Transfer() with { Unit = PriceUnit.PerHour, Quantity = 3 };
        Assert.Equal(3, ServiceBookingRules.Validate(ph, In, Out, 4).Quantity);
    }

    [Fact]
    public void Clean_strips_control_chars()
    {
        Assert.Null(ServiceBookingRules.Clean(" \n\t "));
        Assert.Equal("ab", ServiceBookingRules.Clean("a\r\nb"));
    }
}

public class ServicePricingTests
{
    private static readonly DateOnly In = new(2027, 7, 14);
    private static readonly DateOnly Out = new(2027, 7, 16);
    private static readonly Guid Partner = Guid.NewGuid();
    private static readonly CommissionPolicy Policy = new(1000); // 10%

    private static Quote Calc(params ServiceSelection[] services) =>
        new PricingService().Calculate(new PricingRequest(In, Out, 3, 1,
            [new UnitSelection(Guid.NewGuid(), Partner, 5000, [], Policy)], services, PaymentMode.Deposit, In));

    private static ServiceSelection Svc(PriceUnit unit, int price, int qty = 1, ServiceDetails? d = null) =>
        new(Guid.NewGuid(), Partner, price, unit, null, Policy, qty, d);

    [Fact]
    public void Per_person_uses_service_people_not_all_guests()
    {
        var d = new ServiceDetails(In, null, null, null, 2);
        var line = Calc(Svc(PriceUnit.PerPerson, 400, 1, d)).Lines.Single(l => l.ServiceId is not null);
        Assert.Equal(800, line.LineTotal);
    }

    [Fact]
    public void Per_person_without_details_falls_back_to_all_guests()
    {
        var line = Calc(Svc(PriceUnit.PerPerson, 400)).Lines.Single(l => l.ServiceId is not null);
        Assert.Equal(1600, line.LineTotal);
    }

    [Fact]
    public void Per_person_day_multiplies_by_nights()
    {
        var d = new ServiceDetails(In, null, null, null, 2);
        Assert.Equal(400 * 2 * 2, Calc(Svc(PriceUnit.PerPersonDay, 400, 1, d)).Lines.Last().LineTotal);
    }

    [Fact]
    public void Per_group_is_flat_regardless_of_people()
    {
        var d = new ServiceDetails(In, new TimeOnly(9, 0), "Манас", TransferDirection.Arrival, 4);
        Assert.Equal(2500, Calc(Svc(PriceUnit.PerGroup, 2500, 1, d)).Lines.Last().LineTotal);
    }

    [Fact]
    public void Per_hour_and_per_item_multiply_by_quantity()
    {
        Assert.Equal(1500, Calc(Svc(PriceUnit.PerHour, 500, 3)).Lines.Last().LineTotal);
        Assert.Equal(1000, Calc(Svc(PriceUnit.PerItem, 500, 2)).Lines.Last().LineTotal);
    }

    [Fact]
    public void Service_line_uses_service_date_and_keeps_details()
    {
        var day = Out; // день выезда
        var d = new ServiceDetails(day, new TimeOnly(12, 0), "Кол-Тор", TransferDirection.Departure, 2);
        var line = Calc(Svc(PriceUnit.PerGroup, 2500, 1, d)).Lines.Last();
        Assert.Equal(day, line.DateFrom);
        Assert.Equal(day.AddDays(1), line.DateTo);
        Assert.Equal(d, line.Details);
    }

    [Fact]
    public void Round_trip_transfer_is_two_separate_lines()
    {
        var id = Guid.NewGuid();
        ServiceSelection Leg(DateOnly day, TransferDirection dir) =>
            new(id, Partner, 2500, PriceUnit.PerGroup, null, Policy, 1, new ServiceDetails(day, new TimeOnly(10, 0), "Манас", dir, 2));
        var q = Calc(Leg(In, TransferDirection.Arrival), Leg(Out, TransferDirection.Departure));
        Assert.Equal(2, q.Lines.Count(l => l.ServiceId == id));
        Assert.Equal(5000, q.Lines.Where(l => l.ServiceId == id).Sum(l => l.LineTotal));
    }
}

public class ServiceNoticeTextsTests
{
    [Fact]
    public void Partner_card_shows_service_details_escaped()
    {
        var line = new NoticeLine("Трансфер", 1, new DateOnly(2027, 7, 14), new DateOnly(2027, 7, 15), 2500,
            new DateOnly(2027, 7, 14), "10:30", "Аэропорт <b>Манас</b>", "arrival", 3);
        var info = new PartnerBookingInfo("JL-1", new DateOnly(2027, 7, 14), new DateOnly(2027, 7, 16), 2, 1,
            "Гость", "+996700111222", [line], 2500, 2000);
        var text = Texts.PartnerNewBooking("ru", info);
        Assert.Contains("14.07 10:30", text);
        Assert.Contains("человек: 3", text);
        Assert.Contains("Аэропорт &lt;b&gt;Манас&lt;/b&gt;", text);
        Assert.DoesNotContain("<b>Манас</b>", text);
    }
}
