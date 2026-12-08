using Notification.Worker.Application;
using Notification.Worker.Domain;

namespace Notification.UnitTests;

public class EmailComposerTests
{
    private static readonly GuestContact Avery = new("guest1@grandhotel.example", "Avery");

    private static BookingMail Mail(NotificationKind kind, StayDetails? previous = null) => new(
        Guid.CreateVersion7(), "BookingCreated", kind, Samples.BookingId, Samples.GuestId,
        new StayDetails("103", "Standard", new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 4), 3, 300m), "USD", previous);

    [Theory]
    [InlineData(NotificationKind.Confirmation, "Your booking at the Grand Hotel is confirmed | ההזמנה שלך במלון גרנד אושרה")]
    [InlineData(NotificationKind.Change, "Your booking at the Grand Hotel has changed | ההזמנה שלך במלון גרנד עודכנה")]
    [InlineData(NotificationKind.Cancellation, "Your booking at the Grand Hotel is cancelled | ההזמנה שלך במלון גרנד בוטלה")]
    public void Every_kind_has_an_english_and_a_hebrew_subject(NotificationKind kind, string subject)
    {
        var message = EmailComposer.Compose(Mail(kind), Avery, ["en", "he"]);

        message.Subject.ShouldBe(subject);
        message.To.ShouldBe("guest1@grandhotel.example");
        message.ToName.ShouldBe("Avery");
    }

    [Fact]
    public void Confirmation_lists_the_stay_with_iso_dates_and_invariant_amounts()
    {
        var message = EmailComposer.Compose(Mail(NotificationKind.Confirmation), Avery, ["en", "he"]);

        message.TextBody.ShouldContain("Hello Avery,");
        message.TextBody.ShouldContain("Room 103 (Standard)");
        message.TextBody.ShouldContain("Check-in: 2027-03-01");
        message.TextBody.ShouldContain("Check-out: 2027-03-04 (3 nights)");
        message.TextBody.ShouldContain("Total: 300.00 USD");
        message.TextBody.ShouldContain($"Booking reference: {Samples.BookingId}");
        message.TextBody.ShouldContain("חדר 103 (סטנדרט)");
        message.TextBody.ShouldContain("יציאה: 2027-03-04 (3 לילות)");
    }

    [Fact]
    public void Hebrew_is_rendered_right_to_left_after_english()
    {
        var html = EmailComposer.Compose(Mail(NotificationKind.Confirmation), Avery, ["en", "he"]).HtmlBody;

        var english = html.IndexOf("<div lang=\"en\" dir=\"ltr\">", StringComparison.Ordinal);
        var hebrew = html.IndexOf("<div lang=\"he\" dir=\"rtl\">", StringComparison.Ordinal);
        english.ShouldBeGreaterThanOrEqualTo(0);
        hebrew.ShouldBeGreaterThan(english);
    }

    [Fact]
    public void Change_names_the_previous_stay()
    {
        var previous = new StayDetails("201", "Deluxe", new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 2), 1, 100m);

        var text = EmailComposer.Compose(Mail(NotificationKind.Change, previous), Avery, ["en", "he"]).TextBody;

        text.ShouldContain("Before the change: room 201, 2027-02-01 to 2027-02-02.");
        text.ShouldContain("לפני השינוי: חדר 201, 2027-02-01 עד 2027-02-02.");
    }

    [Fact]
    public void Cancellation_names_the_room_type_and_dates()
    {
        var text = EmailComposer.Compose(Mail(NotificationKind.Cancellation), Avery, ["en"]).TextBody;

        text.ShouldContain("Your booking of a Standard room, 2027-03-01 to 2027-03-04, is cancelled.");
        text.ShouldNotContain("שלום");
    }

    [Fact]
    public void One_night_is_singular()
    {
        var mail = Mail(NotificationKind.Confirmation) with { Stay = new StayDetails("103", "Suite", new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 2), 1, 100m) };

        var text = EmailComposer.Compose(mail, Avery, ["en", "he"]).TextBody;

        text.ShouldContain("(1 night)");
        text.ShouldContain("(לילה אחד)");
        text.ShouldContain("(סוויטה)");
    }

    [Fact]
    public void Values_are_html_encoded()
    {
        var message = EmailComposer.Compose(Mail(NotificationKind.Confirmation), new GuestContact("x@grandhotel.example", "<script>alert(1)</script>"), ["en"]);

        message.HtmlBody.ShouldNotContain("<script>");
        message.HtmlBody.ShouldContain("&lt;script&gt;");
    }

    [Theory]
    [InlineData]
    [InlineData("fr")]
    public void Unsupported_language_lists_are_refused(params string[] languages) =>
        Should.Throw<ArgumentException>(() => EmailComposer.Compose(Mail(NotificationKind.Confirmation), Avery, languages));
}

public class TierUpgradeEmailTests
{
    private static readonly GuestContact Avery = new("guest1@grandhotel.example", "Avery");

    [Fact]
    public void The_upgrade_names_the_tier_and_the_balance_in_both_languages()
    {
        var mail = new TierUpgradeMail(Guid.CreateVersion7(), "LoyaltyTierChanged", Samples.GuestId, "Silver", "Gold", 12_345);

        var message = EmailComposer.Compose(mail, Avery, ["en", "he"]);

        message.Subject.ShouldBe("Welcome to Gold at the Grand Hotel | ברוכים הבאים לדרגת זהב במלון גרנד");
        message.TextBody.ShouldContain("you are now a Gold member");
        message.TextBody.ShouldContain("Your points balance: 12,345");
        message.TextBody.ShouldContain("עלית לדרגת זהב");
        message.HtmlBody.ShouldContain("dir=\"rtl\"");
    }
}
