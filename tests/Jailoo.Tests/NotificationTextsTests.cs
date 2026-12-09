using System.Text;
using Jailoo.Application.Notifications;
using Xunit;

namespace Jailoo.Tests;

public class NotificationTextsTests
{
    private static PartnerBookingInfo Info(string guest = "Азамат") => new(
        "JL-27-0714-3D4M", new DateOnly(2027, 7, 14), new DateOnly(2027, 7, 16), 2, 1, guest, "+996700111222",
        [new NoticeLine("Кол-Тор — Юрта №1", 1, new DateOnly(2027, 7, 14), new DateOnly(2027, 7, 16), 7000)],
        7000, 6300);

    [Fact]
    public void Callback_data_roundtrips_for_all_actions_and_fits_telegram_limit()
    {
        var id = Guid.NewGuid();
        foreach (var action in Enum.GetValues<PartnerAction>())
        {
            var data = CallbackData.Build(action, id);
            Assert.True(Encoding.UTF8.GetByteCount(data) <= 64);
            Assert.True(CallbackData.TryParse(data, out var parsed, out var parsedId));
            Assert.Equal(action, parsed);
            Assert.Equal(id, parsedId);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("c:")]
    [InlineData("c:not-a-guid")]
    [InlineData("zz:5f3c1d54-6d6f-4c5e-a1b2-0d3f6c7a9e11")]
    public void Callback_data_rejects_garbage(string? data) =>
        Assert.False(CallbackData.TryParse(data, out _, out _));

    [Fact]
    public void Partner_card_contains_booking_details_in_both_languages()
    {
        var ru = Texts.PartnerNewBooking("ru", Info());
        Assert.Contains("JL-27-0714-3D4M", ru);
        Assert.Contains("14.07.2027", ru);
        Assert.Contains("2 ноч.", ru);
        Assert.Contains("6 300 сом", ru);
        Assert.Contains("Новая бронь", ru);

        var ky = Texts.PartnerNewBooking("ky", Info());
        Assert.Contains("JL-27-0714-3D4M", ky);
        Assert.Contains("Жаңы бронь", ky);
        Assert.NotEqual(ru, ky);
    }

    [Fact]
    public void Guest_input_is_html_escaped_in_telegram_text()
    {
        var text = Texts.PartnerNewBooking("ru", Info("<b>Хакер</b> & Ко"));
        Assert.DoesNotContain("<b>Хакер</b>", text);
        Assert.Contains("&lt;b&gt;Хакер&lt;/b&gt; &amp; Ко", text);
    }

    [Fact]
    public void Reminder_and_escalation_texts_differ_from_new_booking()
    {
        var info = Info();
        Assert.Contains("Напоминание", Texts.PartnerReminder("ru", info));
        Assert.Contains("Партнёр не отвечает", Texts.AdminEscalation(info, "Кол-Тор", "+996700000001"));
    }

    [Fact]
    public void Money_is_formatted_with_spaces()
    {
        Assert.Equal("7 000 сом", Texts.Som(7000));
        Assert.Equal("0 сом", Texts.Som(0));
        Assert.Equal("1 234 567 сом", Texts.Som(1234567));
    }

    [Fact]
    public void Emails_contain_code_and_are_localized()
    {
        var info = new TouristBookingInfo(
            "JL-27-0714-3D4M", new DateOnly(2027, 7, 14), new DateOnly(2027, 7, 16), 2, 0,
            [new NoticeLine("Юрта <1>", 1, new DateOnly(2027, 7, 14), new DateOnly(2027, 7, 16), 7000)],
            7000, 700, 6300, [new HostContact("Кол-Тор", "+996700000001")], 0);

        var paid = Texts.EmailPaid("ru", info);
        Assert.Contains("JL-27-0714-3D4M", paid.Subject);
        Assert.Contains("JL-27-0714-3D4M", paid.Html);
        Assert.Contains("+996700000001", paid.Html);
        Assert.Contains("Юрта &lt;1&gt;", paid.Html);   // экранирование
        Assert.DoesNotContain("Юрта <1>", paid.Html);

        var confirmedKy = Texts.EmailConfirmed("ky", info);
        Assert.Contains("ырасталды", confirmedKy.Subject);

        // при отказе без записи о возврате показываем предоплату
        var rejected = Texts.EmailRejected("ru", info);
        Assert.Contains("700 сом", rejected.Html);
    }
}
