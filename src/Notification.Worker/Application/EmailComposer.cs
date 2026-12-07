using System.Globalization;
using System.Net;
using System.Text;
using Notification.Worker.Domain;

namespace Notification.Worker.Application;

/// <summary>
/// EN / HE e-mail templates (B-07). One message carries every configured language, in order; Hebrew is rendered
/// right-to-left (<c>dir="rtl"</c>, <c>lang="he"</c>). Dates are ISO (<c>YYYY-MM-DD</c>, hotel-local calendar dates,
/// D-09) and amounts invariant with two decimals, so no culture data is needed in the container. Every value is
/// HTML-encoded in the HTML part.
/// </summary>
public static class EmailComposer
{
    public const string English = "en";
    public const string Hebrew = "he";

    public static readonly IReadOnlyList<string> SupportedLanguages = [English, Hebrew];

    public static EmailMessage Compose(BookingMail mail, GuestContact contact, IReadOnlyList<string> languages)
    {
        ArgumentNullException.ThrowIfNull(mail);
        ArgumentNullException.ThrowIfNull(contact);
        ArgumentNullException.ThrowIfNull(languages);
        if (languages.Count == 0 || languages.Any(language => !SupportedLanguages.Contains(language)))
        {
            throw new ArgumentException("Languages must be a non-empty list of supported languages (en, he).", nameof(languages));
        }

        var parts = languages.Select(language => Template(language, mail, contact)).ToList();
        var subject = string.Join(" | ", parts.Select(part => part.Subject));
        var text = string.Join("\n\n----------\n\n", parts.Select(part => string.Join('\n', part.Lines)));
        var html = new StringBuilder("<!DOCTYPE html><html><body style=\"font-family:Arial,sans-serif\">");
        foreach (var (part, index) in parts.Select((part, index) => (part, index)))
        {
            if (index > 0)
            {
                html.Append("<hr>");
            }

            html.Append(CultureInfo.InvariantCulture, $"<div lang=\"{part.Language}\" dir=\"{(part.Language == Hebrew ? "rtl" : "ltr")}\">");
            foreach (var line in part.Lines)
            {
                html.Append(line.Length == 0 ? "<br>" : $"<p style=\"margin:0 0 4px\">{WebUtility.HtmlEncode(line)}</p>");
            }

            html.Append("</div>");
        }

        html.Append("</body></html>");
        return new EmailMessage(contact.Email, contact.FirstName, subject, text, html.ToString());
    }

    private static Part Template(string language, BookingMail mail, GuestContact contact) => language == Hebrew
        ? HebrewPart(mail, contact)
        : EnglishPart(mail, contact);

    private static Part EnglishPart(BookingMail mail, GuestContact contact)
    {
        var stay = mail.Stay;
        var lines = new List<string> { $"Hello {contact.FirstName},", string.Empty };
        string subject;
        switch (mail.Kind)
        {
            case NotificationKind.Confirmation:
                subject = "Your booking at the Grand Hotel is confirmed";
                lines.Add("Your booking is confirmed.");
                lines.AddRange(StayLinesEn(stay, mail.Currency));
                break;
            case NotificationKind.Change:
                subject = "Your booking at the Grand Hotel has changed";
                lines.Add("Your booking has changed. The new details:");
                lines.AddRange(StayLinesEn(stay, mail.Currency));
                if (mail.PreviousStay is { } previous)
                {
                    lines.Add($"Before the change: room {previous.RoomNumber}, {Date(previous.CheckIn)} to {Date(previous.CheckOut)}.");
                }

                break;
            default:
                subject = "Your booking at the Grand Hotel is cancelled";
                lines.Add($"Your booking of a {stay.RoomType} room, {Date(stay.CheckIn)} to {Date(stay.CheckOut)}, is cancelled.");
                break;
        }

        lines.Add($"Booking reference: {mail.BookingId}");
        lines.Add(string.Empty);
        lines.Add(mail.Kind == NotificationKind.Cancellation ? "We hope to welcome you another time." : "We look forward to welcoming you.");
        lines.Add("Grand Hotel");
        return new Part(English, subject, lines);
    }

    private static Part HebrewPart(BookingMail mail, GuestContact contact)
    {
        var stay = mail.Stay;
        var lines = new List<string> { $"שלום {contact.FirstName},", string.Empty };
        string subject;
        switch (mail.Kind)
        {
            case NotificationKind.Confirmation:
                subject = "ההזמנה שלך במלון גרנד אושרה";
                lines.Add("ההזמנה שלך אושרה.");
                lines.AddRange(StayLinesHe(stay, mail.Currency));
                break;
            case NotificationKind.Change:
                subject = "ההזמנה שלך במלון גרנד עודכנה";
                lines.Add("ההזמנה שלך עודכנה. הפרטים החדשים:");
                lines.AddRange(StayLinesHe(stay, mail.Currency));
                if (mail.PreviousStay is { } previous)
                {
                    lines.Add($"לפני השינוי: חדר {previous.RoomNumber}, {Date(previous.CheckIn)} עד {Date(previous.CheckOut)}.");
                }

                break;
            default:
                subject = "ההזמנה שלך במלון גרנד בוטלה";
                lines.Add($"ההזמנה שלך לחדר {RoomTypeHe(stay.RoomType)}, {Date(stay.CheckIn)} עד {Date(stay.CheckOut)}, בוטלה.");
                break;
        }

        lines.Add($"מספר הזמנה: {mail.BookingId}");
        lines.Add(string.Empty);
        lines.Add(mail.Kind == NotificationKind.Cancellation ? "נשמח לארח אותך בפעם אחרת." : "נשמח לארח אותך.");
        lines.Add("מלון גרנד");
        return new Part(Hebrew, subject, lines);
    }

    private static IEnumerable<string> StayLinesEn(StayDetails stay, string currency) =>
    [
        $"Room {stay.RoomNumber} ({stay.RoomType})",
        $"Check-in: {Date(stay.CheckIn)}",
        $"Check-out: {Date(stay.CheckOut)} ({stay.Nights} {(stay.Nights == 1 ? "night" : "nights")})",
        $"Total: {Amount(stay.TotalAmount)} {currency}",
    ];

    private static IEnumerable<string> StayLinesHe(StayDetails stay, string currency) =>
    [
        $"חדר {stay.RoomNumber} ({RoomTypeHe(stay.RoomType)})",
        $"כניסה: {Date(stay.CheckIn)}",
        $"יציאה: {Date(stay.CheckOut)} ({(stay.Nights == 1 ? "לילה אחד" : $"{stay.Nights} לילות")})",
        $"סה\"כ: {Amount(stay.TotalAmount)} {currency}",
    ];

    private static string RoomTypeHe(string roomType) => roomType switch
    {
        "Standard" => "סטנדרט",
        "Deluxe" => "דלוקס",
        "Suite" => "סוויטה",
        _ => roomType,
    };

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Amount(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private sealed record Part(string Language, string Subject, IReadOnlyList<string> Lines);
}
