using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Notification.Worker.Application;
using Notification.Worker.Domain;

namespace Notification.UnitTests;

public class NotifyGuestTests
{
    private readonly FakeStore _store = new();
    private readonly FakeContacts _contacts = new();
    private readonly FakeEmail _email = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private NotifyGuest Handler(params string[] languages)
    {
        var options = new NotificationOptions();
        foreach (var language in languages)
        {
            options.Languages.Add(language);
        }

        return new NotifyGuest(_store, _contacts, _email, Options.Create(options), TimeProvider.System, NullLogger<NotifyGuest>.Instance);
    }

    private static BookingMail Mail(Guid? eventId = null) => EnvelopeReader.Read(Samples.Envelope("BookingCreated", Samples.Created(), eventId));

    [Fact]
    public async Task Sends_one_email_and_logs_it_with_ids_only()
    {
        _contacts.Add(Samples.GuestId, new GuestContact("guest1@grandhotel.example", "Avery"));
        var mail = Mail();

        await Handler().HandleAsync(mail, Ct);

        _email.Sent.ShouldHaveSingleItem().To.ShouldBe("guest1@grandhotel.example");
        var logged = _store.Completed.ShouldHaveSingleItem();
        logged.SourceEventId.ShouldBe(mail.EventId);
        logged.Outcome.ShouldBe(NotificationOutcome.Sent);
        logged.Kind.ShouldBe(NotificationKind.Confirmation);
        logged.Languages.ShouldBe("en,he");
        logged.BookingId.ShouldBe(Samples.BookingId);
    }

    [Fact]
    public async Task A_tier_upgrade_sends_one_email_logged_without_a_booking()
    {
        _contacts.Add(Samples.GuestId, new GuestContact("guest1@grandhotel.example", "Avery"));
        var mail = new TierUpgradeMail(Guid.CreateVersion7(), "LoyaltyTierChanged", Samples.GuestId, null, "Silver", 5_000);

        await Handler().HandleAsync(mail, Ct);
        await Handler().HandleAsync(mail, Ct);

        _email.Sent.ShouldHaveSingleItem().Subject.ShouldStartWith("Welcome to Silver");
        var logged = _store.Completed.ShouldHaveSingleItem();
        logged.Kind.ShouldBe(NotificationKind.TierUpgrade);
        logged.BookingId.ShouldBeNull();
        logged.GuestId.ShouldBe(Samples.GuestId);
        logged.Outcome.ShouldBe(NotificationOutcome.Sent);
    }

    [Fact]
    public async Task Configured_languages_are_used()
    {
        _contacts.Add(Samples.GuestId, new GuestContact("guest1@grandhotel.example", "Avery"));

        await Handler("he").HandleAsync(Mail(), Ct);

        _email.Sent.ShouldHaveSingleItem().Subject.ShouldBe("ההזמנה שלך במלון גרנד אושרה");
        _store.Completed.ShouldHaveSingleItem().Languages.ShouldBe("he");
    }

    [Fact]
    public async Task A_duplicate_does_nothing()
    {
        var mail = Mail();
        _store.Processed.Add(mail.EventId);

        await Handler().HandleAsync(mail, Ct);

        _contacts.Calls.ShouldBe(0);
        _email.Sent.ShouldBeEmpty();
        _store.Completed.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_unknown_guest_is_logged_as_skipped_without_an_email()
    {
        await Handler().HandleAsync(Mail(), Ct);

        _email.Sent.ShouldBeEmpty();
        _store.Completed.ShouldHaveSingleItem().Outcome.ShouldBe(NotificationOutcome.SkippedGuestNotFound);
    }

    [Fact]
    public async Task A_failed_send_completes_nothing_so_the_message_is_retried()
    {
        _contacts.Add(Samples.GuestId, new GuestContact("guest1@grandhotel.example", "Avery"));
        _email.Fail = true;

        await Should.ThrowAsync<IOException>(() => Handler().HandleAsync(Mail(), Ct));

        _store.Completed.ShouldBeEmpty();
        _store.Disposed.ShouldBe(1);
    }

    internal sealed class FakeStore : INotificationStore
    {
        public HashSet<Guid> Processed { get; } = [];

        public List<SentNotification> Completed { get; } = [];

        public List<Guid> Purged { get; } = [];

        public int Disposed { get; private set; }

        public Task<IInboxTransaction> BeginAsync(Guid eventId, CancellationToken cancellationToken) =>
            Task.FromResult<IInboxTransaction>(new Transaction(this, eventId, !Processed.Add(eventId)));

        private sealed class Transaction(FakeStore store, Guid eventId, bool duplicate) : IInboxTransaction
        {
            public bool IsDuplicate => duplicate;

            public Task CompleteAsync(SentNotification notification, CancellationToken cancellationToken)
            {
                notification.SourceEventId.ShouldBe(eventId);
                store.Completed.Add(notification);
                return Task.CompletedTask;
            }

            public Task<int> CompletePurgeAsync(Guid guestId, CancellationToken cancellationToken)
            {
                store.Purged.Add(guestId);
                return Task.FromResult(2);
            }

            public ValueTask DisposeAsync()
            {
                store.Disposed++;
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class FakeContacts : IGuestContactClient
    {
        private readonly Dictionary<Guid, GuestContact> _contacts = [];

        public int Calls { get; private set; }

        public void Add(Guid guestId, GuestContact contact) => _contacts[guestId] = contact;

        public Task<GuestContact?> FindAsync(Guid guestId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_contacts.GetValueOrDefault(guestId));
        }
    }

    private sealed class FakeEmail : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public bool Fail { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new IOException("SMTP down");
            }

            Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}
