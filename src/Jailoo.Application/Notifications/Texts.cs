using System.Globalization;
using System.Net;
using System.Text;
using Jailoo.Application.Common;

namespace Jailoo.Application.Notifications;

/// <summary>
/// Тексты Telegram (HTML) и писем ru/ky. Любые пользовательские значения экранируются.
/// Кыргызские тексты требуют проверки носителем языка.
/// </summary>
public static class Texts
{
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string D(DateOnly d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    private static string Short(DateOnly d) => d.ToString("dd.MM", CultureInfo.InvariantCulture);
    private static int Nights(DateOnly a, DateOnly b) => Math.Max(0, b.DayNumber - a.DayNumber);

    private static string LinePeriod(NoticeLine l) =>
        l.ServiceDate is { } d
            ? Short(d) + (l.ServiceTime is { } t ? " " + E(t) : "")
            : $"{Short(l.From)}–{Short(l.To)}";

    /// <summary>Строка деталей услуги: направление, место встречи, число людей. null — если деталей нет.</summary>
    private static string? ServiceDetail(string lang, NoticeLine l)
    {
        var parts = new List<string>();
        if (l.Direction == "arrival") parts.Add(L.Pick(lang, "встреча (прилёт/приезд)", "тосуп алуу"));
        else if (l.Direction == "departure") parts.Add(L.Pick(lang, "отвоз", "узатуу"));
        if (!string.IsNullOrWhiteSpace(l.MeetingPoint)) parts.Add(L.Pick(lang, "место: ", "жер: ") + E(l.MeetingPoint));
        if (l.People is { } p) parts.Add(L.Pick(lang, $"человек: {p}", $"адам: {p}"));
        return parts.Count == 0 ? null : "📍 " + string.Join(", ", parts);
    }

    public static string Som(int n) => n.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', ' ') + " сом";

    // ------------------------------------------------------------------ Telegram

    public static string BtnConfirm(string lang) => L.Pick(lang, "✅ Подтвердить", "✅ Ырастоо");
    public static string BtnReject(string lang) => L.Pick(lang, "❌ Отклонить", "❌ Четке кагуу");

    public static string PartnerNewBooking(string lang, PartnerBookingInfo b) =>
        Card(lang, b, L.Pick(lang, "🔔 <b>Новая бронь</b>", "🔔 <b>Жаңы бронь</b>"));

    public static string PartnerReminder(string lang, PartnerBookingInfo b) =>
        Card(lang, b, L.Pick(lang, "⏰ <b>Напоминание: бронь ждёт ответа</b>", "⏰ <b>Эскертүү: бронь жооп күтүп жатат</b>"));

    private static string Card(string lang, PartnerBookingInfo b, string header)
    {
        var nights = Nights(b.CheckIn, b.CheckOut);
        var sb = new StringBuilder();
        sb.AppendLine($"{header} {E(b.Code)}");
        sb.AppendLine(L.Pick(lang,
            $"Заезд: {D(b.CheckIn)} — выезд: {D(b.CheckOut)} ({nights} ноч.)",
            $"Келүү: {D(b.CheckIn)} — чыгуу: {D(b.CheckOut)} ({nights} түн)"));
        sb.AppendLine(L.Pick(lang,
            $"Гостей: {b.Adults} взр., {b.Children} дет.",
            $"Конок: {b.Adults} чоң, {b.Children} бала"));
        sb.AppendLine(L.Pick(lang, "Гость: ", "Конок: ") + $"{E(b.GuestName)}, {E(b.GuestPhone)}");
        sb.AppendLine();
        foreach (var l in b.Lines)
        {
            sb.AppendLine($"• {E(l.Name)} ×{l.Quantity}, {LinePeriod(l)} — {Som(l.LineTotal)}");
            if (ServiceDetail(lang, l) is { } det) sb.AppendLine("   " + det);
        }
        sb.AppendLine();
        sb.AppendLine(L.Pick(lang, $"Сумма по вашим позициям: {Som(b.PartnerTotal)}", $"Сиздин позициялар боюнча сумма: {Som(b.PartnerTotal)}"));
        sb.Append(L.Pick(lang, $"Гость доплатит на месте: {Som(b.PartnerOnSite)}", $"Конок жеринде төлөйт: {Som(b.PartnerOnSite)}"));
        return sb.ToString();
    }

    public static string AdminEscalation(PartnerBookingInfo b, string partnerName, string partnerPhone) =>
        $"⚠️ <b>Партнёр не отвечает 2 часа</b>\nБронь {E(b.Code)}, партнёр: {E(partnerName)}, {E(partnerPhone)}\n" +
        $"Заезд {D(b.CheckIn)} — выезд {D(b.CheckOut)}, гость {E(b.GuestName)}, {E(b.GuestPhone)}.\n" +
        "Свяжитесь с партнёром или подтвердите/отклоните бронь за него кнопками ниже.";

    public static string AdminPartnerWithoutTelegram(string partnerName) =>
        $"ℹ️ У партнёра {E(partnerName)} не привязан Telegram. Новая бронь пришла вам:\n\n";

    public static string AdminBtnConfirm => "✅ Подтвердить за партнёра";
    public static string AdminBtnReject => "❌ Отклонить";

    public static string PartnerCancelled(string lang, string code, DateOnly from, DateOnly to) => L.Pick(lang,
        $"🚫 <b>Бронь {E(code)} отменена гостем</b>\nДаты {D(from)} — {D(to)} снова свободны.",
        $"🚫 <b>{E(code)} бронун конок жокко чыгарды</b>\n{D(from)} — {D(to)} күндөрү кайра бош.");

    public static string Linked(string lang) => L.Pick(lang,
        "✅ Telegram привязан. Сюда будут приходить новые брони с кнопками «Подтвердить» и «Отклонить».",
        "✅ Telegram байланышты. Жаңы бронлор ушул жерге «Ырастоо» жана «Четке кагуу» баскычтары менен келет.");

    public static string LinkFailed(string lang) => L.Pick(lang,
        "Ссылка недействительна или устарела. Запросите новую в личном кабинете.",
        "Шилтеме жараксыз же эскирген. Жеке кабинеттен жаңысын сураңыз.");

    public static string Welcome(string lang) => L.Pick(lang,
        "Здравствуйте! Это бот «Жайлоо» для хозяев. Чтобы привязать аккаунт, откройте ссылку из личного кабинета.",
        "Саламатсызбы! Бул «Жайлоо» ээлери үчүн бот. Аккаунтту байлоо үчүн жеке кабинеттеги шилтемени ачыңыз.");

    public static string ChatId(long id) => $"Chat id: <code>{id}</code>";

    public static string Confirmed(string lang) => L.Pick(lang, "✅ Вы подтвердили бронь", "✅ Сиз бронду ырастадыңыз");
    public static string Rejected(string lang) => L.Pick(lang, "❌ Вы отклонили бронь, гостю вернутся деньги", "❌ Сиз бронду четке кагдыңыз, конокко акча кайтарылат");
    public static string ConfirmedByAdmin => "✅ Бронь подтверждена администратором";
    public static string RejectedByAdmin => "❌ Бронь отклонена администратором, деньги возвращаются гостю";

    // ------------------------------------------------------------------ Email

    public static (string Subject, string Html) EmailPaid(string lang, TouristBookingInfo b) => (
        L.Pick(lang, $"Оплата получена — бронь {b.Code}", $"Төлөм алынды — {b.Code} бронь"),
        Wrap(L.Pick(lang, "Оплата получена", "Төлөм алынды"),
            L.Pick(lang,
                "Мы получили вашу оплату и отправили бронь хозяину на подтверждение. Как только он подтвердит, вы получите письмо.",
                "Төлөмүңүздү алдык, бронду ээсине ырастоо үчүн жөнөттүк. Ал ырастаганда сизге кат келет."),
            Details(lang, b, showHosts: true)));

    public static (string Subject, string Html) EmailConfirmed(string lang, TouristBookingInfo b) => (
        L.Pick(lang, $"Бронь подтверждена — {b.Code}", $"Бронь ырасталды — {b.Code}"),
        Wrap(L.Pick(lang, "Бронь подтверждена", "Бронь ырасталды"),
            L.Pick(lang,
                "Хозяин подтвердил вашу бронь. Покажите код брони при заезде.",
                "Ээси бронуңузду ырастады. Келгенде бронь кодун көрсөтүңүз."),
            Details(lang, b, showHosts: true)));

    public static (string Subject, string Html) EmailRejected(string lang, TouristBookingInfo b)
    {
        var refund = Som(b.RefundedAmount > 0 ? b.RefundedAmount : b.PaidOnline);
        return (
            L.Pick(lang, $"Бронь не подтверждена — {b.Code}", $"Бронь ырасталган жок — {b.Code}"),
            Wrap(L.Pick(lang, "Бронь не подтверждена", "Бронь ырасталган жок"),
                L.Pick(lang,
                    $"К сожалению, хозяин не смог принять вас на эти даты. Мы возвращаем оплату: {refund}.",
                    $"Тилекке каршы, ээси сизди бул күндөргө кабыл ала алган жок. Төлөмдү кайтарабыз: {refund}."),
                Details(lang, b, showHosts: false)));
    }

    private static string Details(string lang, TouristBookingInfo b, bool showHosts)
    {
        var sb = new StringBuilder();
        sb.Append("<table style=\"border-collapse:collapse;margin-top:16px\">");
        Row(sb, L.Pick(lang, "Код брони", "Бронь коду"), $"<b>{E(b.Code)}</b>");
        Row(sb, L.Pick(lang, "Заезд", "Келүү"), D(b.CheckIn));
        Row(sb, L.Pick(lang, "Выезд", "Чыгуу"), D(b.CheckOut));
        Row(sb, L.Pick(lang, "Гостей", "Конок"), L.Pick(lang, $"{b.Adults} взр., {b.Children} дет.", $"{b.Adults} чоң, {b.Children} бала"));
        foreach (var l in b.Lines)
            Row(sb, E(l.Name), $"×{l.Quantity}, {LinePeriod(l)} — {Som(l.LineTotal)}" +
                (ServiceDetail(lang, l) is { } det ? "<br>" + det : ""));
        Row(sb, L.Pick(lang, "Всего", "Бардыгы"), Som(b.Total));
        Row(sb, L.Pick(lang, "Оплачено онлайн", "Онлайн төлөндү"), Som(b.PaidOnline));
        Row(sb, L.Pick(lang, "Оплатить на месте", "Жеринде төлөйсүз"), Som(b.PayOnSite));
        if (showHosts)
            foreach (var h in b.Hosts)
                Row(sb, L.Pick(lang, "Хозяин", "Ээси"), $"{E(h.Name)}, {E(h.Phone)}");
        sb.Append("</table>");
        return sb.ToString();
    }

    private static void Row(StringBuilder sb, string k, string v) =>
        sb.Append($"<tr><td style=\"padding:4px 12px 4px 0;color:#666\">{k}</td><td style=\"padding:4px 0\">{v}</td></tr>");

    private static string Wrap(string title, string text, string details) =>
        "<div style=\"font-family:Arial,sans-serif;max-width:560px;margin:0 auto;padding:16px;color:#222\">" +
        $"<h2 style=\"margin:0 0 12px\">{E(title)}</h2><p>{E(text)}</p>{details}</div>";
}
