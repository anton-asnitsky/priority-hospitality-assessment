using System.Text;
using System.Text.Json;
using Booking.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Notification.Worker.Application;
using Notification.Worker.Domain;
using RabbitMQ.Client;

namespace Notification.IntegrationTests;

/// <summary>
/// F-52 end to end inside the worker: booking.events -> notification.* queues -> inbox -> e-mail in Mailpit, plus
/// duplicates, unknown guests, the retry tiers and the dead-letter queue (ADR 0006, T-40).
/// </summary>
[Collection(NotificationTestGroup.Name)]
public sealed class NotificationWorkerTests(NotificationFixture fixture) : IAsyncLifetime
{
    private readonly WorkerFactory _worker = new(fixture);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _worker.StartAsync(Ct);

    public async ValueTask DisposeAsync() => await _worker.DisposeAsync();

    [Fact]
    public async Task A_booking_is_confirmed_by_one_email_in_english_and_hebrew_even_when_delivered_twice()
    {
        var (guestId, email) = Guest(out var contact);
        _worker.Contacts.Add(guestId, contact);
        var eventId = Guid.CreateVersion7();
        var data = Created(guestId);
        var body = WorkerFactory.Envelope(BookingEvents.Created, data, eventId);

        await _worker.PublishAsync(BookingEvents.CreatedRoutingKey, body, eventId, Ct);
        await _worker.PublishAsync(BookingEvents.CreatedRoutingKey, body, eventId, Ct);

        var messages = await WaitForMailAsync(email, 1);
        await Task.Delay(1500, Ct); // room for a (wrong) second e-mail
        messages = await WaitForMailAsync(email, 1);
        var message = messages.GetProperty("messages")[0];
        message.GetProperty("Subject").GetString().ShouldBe("Your booking at the Grand Hotel is confirmed | ההזמנה שלך במלון גרנד אושרה");
        message.GetProperty("To")[0].GetProperty("Address").GetString().ShouldBe(email);
        var full = await fixture.ReadMailAsync(message.GetProperty("ID").GetString()!, Ct);
        full.GetProperty("Text").GetString()!.ShouldContain("Room 103 (Standard)");
        full.GetProperty("HTML").GetString()!.ShouldContain("dir=\"rtl\"");

        await using var db = fixture.CreateAppContext();
        var log = await db.Notifications.SingleAsync(n => n.SourceEventId == eventId, Ct);
        log.Outcome.ShouldBe(NotificationOutcome.Sent);
        log.Kind.ShouldBe(NotificationKind.Confirmation);
        log.GuestId.ShouldBe(guestId);
        (await db.ProcessedMessages.CountAsync(m => m.EventId == eventId, Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task Changes_and_cancellations_are_emailed()
    {
        var (guestId, email) = Guest(out var contact);
        _worker.Contacts.Add(guestId, contact);
        var changed = new BookingDatesChangedV1(Guid.CreateVersion7(), 1, guestId,
            new BookingStayV1(5, "201", "Deluxe", new DateOnly(2027, 4, 2), new DateOnly(2027, 4, 4), 2, 200m),
            new BookingStayV1(3, "103", "Standard", new DateOnly(2027, 4, 1), new DateOnly(2027, 4, 2), 1, 100m), "USD", "Static", null);
        var cancelled = new BookingCancelledV1(changed.BookingId, 1, guestId, 5, "Deluxe", new DateOnly(2027, 4, 2), new DateOnly(2027, 4, 4), 2, 200m, "USD", DateTimeOffset.UtcNow, null);

        await PublishAsync(BookingEvents.DatesChangedRoutingKey, BookingEvents.DatesChanged, changed);
        await PublishAsync(BookingEvents.CancelledRoutingKey, BookingEvents.Cancelled, cancelled);

        var messages = await WaitForMailAsync(email, 2);
        messages.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("Subject").GetString()).ShouldBe(
            ["Your booking at the Grand Hotel has changed | ההזמנה שלך במלון גרנד עודכנה", "Your booking at the Grand Hotel is cancelled | ההזמנה שלך במלון גרנד בוטלה"],
            ignoreOrder: true);
    }

    [Fact]
    public async Task A_guest_booking_api_does_not_know_gets_no_email_and_the_skip_is_logged()
    {
        var guestId = Guid.CreateVersion7();
        var eventId = await PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, Created(guestId));

        var log = await WaitForLogAsync(eventId);

        log.Outcome.ShouldBe(NotificationOutcome.SkippedGuestNotFound);
        _worker.Contacts.Calls(guestId).ShouldBe(1);
    }

    [Fact]
    public async Task An_erased_guests_send_log_is_deleted_and_other_guests_rows_stay()
    {
        var erased = Guid.CreateVersion7();
        var other = Guid.CreateVersion7();
        var erasedLog = await PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, Created(erased));
        var otherLog = await PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, Created(other));
        await WaitForLogAsync(erasedLog);
        await WaitForLogAsync(otherLog);
        var eventId = Guid.CreateVersion7();
        var body = WorkerFactory.Envelope(
            BookingEvents.GuestErased, new GuestErasedV1(erased, DateTimeOffset.UtcNow, "Guest", ["Bookings", "AuditLog"]), eventId, $"guest-{erased}");

        await _worker.PublishAsync(BookingEvents.GuestErasedRoutingKey, body, eventId, Ct);

        for (var i = 0; i < 150; i++)
        {
            await using var poll = fixture.CreateAppContext();
            if (await poll.ProcessedMessages.AnyAsync(m => m.EventId == eventId, Ct))
            {
                break;
            }

            await Task.Delay(100, Ct);
        }

        await using var db = fixture.CreateAppContext();
        (await db.ProcessedMessages.CountAsync(m => m.EventId == eventId, Ct)).ShouldBe(1);
        (await db.Notifications.CountAsync(n => n.GuestId == erased, Ct)).ShouldBe(0);
        (await db.Notifications.CountAsync(n => n.GuestId == other, Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task A_failing_contact_lookup_is_retried_through_a_delay_tier_and_then_succeeds()
    {
        var (guestId, email) = Guest(out var contact);
        // Three in-process attempts fail, the message waits in notification.delay.10s, then the fourth attempt works.
        _worker.Contacts.Add(guestId, contact, failures: 3);

        await PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, Created(guestId));

        await WaitForMailAsync(email, 1);
        _worker.Contacts.Calls(guestId).ShouldBe(4);
    }

    [Fact]
    public async Task A_message_that_keeps_failing_ends_in_the_dead_letter_queue_with_its_reason()
    {
        var (guestId, _) = Guest(out var contact);
        _worker.Contacts.Add(guestId, contact, failures: int.MaxValue);

        var eventId = await PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, Created(guestId));

        var dead = await WaitForDeadLetterAsync(eventId);
        Header(dead, MessageHeaders.FailureReason).ShouldBe("retries_exhausted: HttpRequestException", string.Join("; ", dead.BasicProperties.Headers!.Select(h => h.Key + "=" + Header(dead, h.Key))));
        Header(dead, MessageHeaders.RetryCount).ShouldBe("3");
        // 3 attempts per delivery: the first delivery and one after each of the three delay tiers.
        _worker.Contacts.Calls(guestId).ShouldBe(12);
        await using var db = fixture.CreateAppContext();
        (await db.ProcessedMessages.AnyAsync(m => m.EventId == eventId, Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_malformed_message_is_dead_lettered_at_once_without_retries()
    {
        var eventId = Guid.CreateVersion7();

        await _worker.PublishAsync(BookingEvents.CreatedRoutingKey, Encoding.UTF8.GetBytes("{ not json"), eventId, Ct);

        var dead = await WaitForDeadLetterAsync(eventId);
        Header(dead, MessageHeaders.FailureReason).ShouldBe("schema_invalid: JsonException");
        Header(dead, MessageHeaders.RetryCount).ShouldBeNull();
    }

    private async Task<Guid> PublishAsync(string routingKey, string eventType, object data)
    {
        var eventId = Guid.CreateVersion7();
        await _worker.PublishAsync(routingKey, WorkerFactory.Envelope(eventType, data, eventId), eventId, Ct);
        return eventId;
    }

    private static (Guid GuestId, string Email) Guest(out GuestContact contact)
    {
        var guestId = Guid.CreateVersion7();
        var email = $"it-{guestId:N}@grandhotel.example";
        contact = new GuestContact(email, "Noa");
        return (guestId, email);
    }

    private static BookingCreatedV1 Created(Guid guestId) => new(
        Guid.CreateVersion7(), 1, guestId, 3, "103", "Standard", new DateOnly(2027, 4, 1), new DateOnly(2027, 4, 3), 2, "Confirmed", 200m, "USD", "Static", null);

    private async Task<JsonElement> WaitForMailAsync(string email, int count)
    {
        JsonElement result = default;
        for (var i = 0; i < 150; i++)
        {
            result = await fixture.SearchMailAsync($"to:{email}", Ct);
            if (result.GetProperty("messages_count").GetInt32() >= count)
            {
                break;
            }

            await Task.Delay(100, Ct);
        }

        result.GetProperty("messages_count").GetInt32().ShouldBe(count);
        return result;
    }

    private async Task<SentNotification> WaitForLogAsync(Guid eventId)
    {
        for (var i = 0; i < 150; i++)
        {
            await using var db = fixture.CreateAppContext();
            if (await db.Notifications.SingleOrDefaultAsync(n => n.SourceEventId == eventId, Ct) is { } log)
            {
                return log;
            }

            await Task.Delay(100, Ct);
        }

        throw new ShouldAssertException($"No notification was logged for {eventId}.");
    }

    /// <summary>Reads notification.dead-letter as admin, keeping other tests' messages in the queue.</summary>
    private async Task<BasicGetResult> WaitForDeadLetterAsync(Guid eventId)
    {
        await using var connection = await fixture.ConnectAsync("admin", NotificationFixture.AdminPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);
        for (var i = 0; i < 200; i++)
        {
            var others = new List<ulong>();
            while (await channel.BasicGetAsync("notification.dead-letter", autoAck: false, Ct) is { } message)
            {
                if (message.BasicProperties.MessageId == eventId.ToString())
                {
                    await channel.BasicAckAsync(message.DeliveryTag, false, Ct);
                    foreach (var tag in others)
                    {
                        await channel.BasicNackAsync(tag, false, requeue: true, Ct);
                    }

                    return message;
                }

                others.Add(message.DeliveryTag);
            }

            foreach (var tag in others)
            {
                await channel.BasicNackAsync(tag, false, requeue: true, Ct);
            }

            await Task.Delay(100, Ct);
        }

        throw new ShouldAssertException($"{eventId} did not reach notification.dead-letter.");
    }

    private static string? Header(BasicGetResult message, string name) =>
        message.BasicProperties.Headers?.TryGetValue(name, out var value) == true
            ? value switch
            {
                byte[] bytes => Encoding.UTF8.GetString(bytes),
                null => null,
                _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture),
            }
            : null;
}
