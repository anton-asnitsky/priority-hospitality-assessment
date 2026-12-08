using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Booking.Api.Auth;
using Booking.Api.Realtime;
using Booking.Application.Abstractions;
using Booking.Application.Security;
using Booking.Contracts;
using Booking.Domain.Bookings;
using Booking.Infrastructure.Messaging;
using Booking.Infrastructure.Realtime;
using BuildingBlocks.Messaging;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.UnitTests.Infrastructure;

/// <summary>F-66: what a push carries, who receives it, and the push queue's topology.</summary>
public class RealtimePushTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid BookingId = Guid.CreateVersion7();
    private static readonly Guid GuestId = Guid.CreateVersion7();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(BookingEvents.Created, "Confirmed")]
    [InlineData(BookingEvents.DatesChanged, "Confirmed")]
    [InlineData(BookingEvents.Cancelled, "Cancelled")]
    public void A_booking_event_becomes_a_change_with_ids_status_and_version(string eventType, string status)
    {
        var change = RealtimeEventReader.Read(Envelope(eventType, Data(eventType), streamVersion: 4));

        change.ShouldBe(new BookingChange(BookingId, GuestId, 1, status, 4));
    }

    [Theory]
    [InlineData("{not json", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":2,"occurredAt":"2026-12-08T08:00:00Z","correlationId":"c","producer":"booking","streamId":"s","streamVersion":1,"data":{}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2026-12-08T08:00:00Z","correlationId":"c","producer":"loyalty","streamId":"s","streamVersion":1,"data":{}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"GuestErased","version":1,"occurredAt":"2026-12-08T08:00:00Z","correlationId":"c","producer":"booking","streamId":"s","streamVersion":1,"data":{}}""", "unknown_event_type")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCancelled","version":1,"occurredAt":"2026-12-08T08:00:00Z","correlationId":"c","producer":"booking","streamId":"s","streamVersion":1,"data":[]}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCancelled","version":1,"occurredAt":"2026-12-08T08:00:00Z","correlationId":"c","producer":"booking","streamId":"s","streamVersion":1,"data":{"bookingId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","hotelId":0}}""", "schema_invalid")]
    public void Anything_else_is_a_permanent_failure(string body, string reason)
    {
        var error = Should.Throw<PermanentMessageException>(() => RealtimeEventReader.Read(Encoding.UTF8.GetBytes(body)));

        error.Reason.ShouldBe(reason);
    }

    [Fact]
    public void One_save_pushes_each_booking_once_with_its_last_version_and_current_status()
    {
        var stay = StayPeriod.Create(new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 13)).Value;
        var booking = BookingEntity.Create(GuestId, roomId: 6, stay, 300m, Now);
        var created = booking.DomainEvents[0];
        booking.Cancel(new DateOnly(2027, 1, 1), Now).IsSuccess.ShouldBeTrue();
        var cancelled = booking.DomainEvents[1];

        var changes = BookingChanges.From([new PendingEvents(booking, [new RecordedEvent(created, Guid.CreateVersion7(), 1), new RecordedEvent(cancelled, Guid.CreateVersion7(), 2)])]);

        changes.ShouldHaveSingleItem().ShouldBe(new BookingChange(booking.Id, GuestId, 1, "Cancelled", 2));
        BookingChanges.From([new PendingEvents(booking, [])]).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Guest", true, null, "guest:")]
    [InlineData("Staff", false, "1", "staff:1")]
    [InlineData("Staff", false, "2", "staff:2")]
    [InlineData("Admin", false, null, "staff:all")]
    public void Each_role_joins_the_groups_chosen_from_its_token(string role, bool withGuestId, string? hotel, string expected)
    {
        var claims = new List<Claim> { new("sub", Guid.CreateVersion7().ToString()), new(AuthClaims.Role, role) };
        if (withGuestId)
        {
            claims.Add(new Claim(AuthClaims.GuestId, GuestId.ToString()));
        }

        if (hotel is not null)
        {
            claims.Add(new Claim(AuthClaims.HotelIds, hotel));
        }

        var groups = BookingsHub.GroupsOf(new PrincipalCurrentUser(new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"))));

        groups.ShouldBe([withGuestId ? expected + GuestId : expected]);
    }

    [Fact]
    public void F72_staff_of_two_hotels_join_both_and_a_malformed_hotel_claim_joins_none()
    {
        static ClaimsPrincipal Staff(params string[] hotels) => new(new ClaimsIdentity(
            [new Claim(AuthClaims.Role, "Staff"), .. hotels.Select(h => new Claim(AuthClaims.HotelIds, h))], "Bearer"));

        BookingsHub.GroupsOf(new PrincipalCurrentUser(Staff("1", "2"))).ShouldBe(["staff:1", "staff:2"]);
        BookingsHub.GroupsOf(new PrincipalCurrentUser(Staff("1", "x"))).ShouldBeEmpty();
        BookingsHub.GroupsOf(new PrincipalCurrentUser(Staff("0"))).ShouldBeEmpty();
        BookingsHub.GroupsOf(new PrincipalCurrentUser(Staff())).ShouldBeEmpty();
    }

    [Fact]
    public void Without_a_role_or_guest_id_there_is_no_group()
    {
        var guestWithoutId = new ClaimsPrincipal(new ClaimsIdentity([new Claim(AuthClaims.Role, "Guest")], "Bearer"));
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity([new Claim(AuthClaims.Role, "Admin")]));

        BookingsHub.GroupsOf(new PrincipalCurrentUser(guestWithoutId)).ShouldBeEmpty();
        BookingsHub.GroupsOf(new PrincipalCurrentUser(anonymous)).ShouldBeEmpty("not authenticated");
        BookingsHub.GroupsOf(new PrincipalCurrentUser(null)).ShouldBeEmpty();
        new PrincipalCurrentUser(guestWithoutId).Role.ShouldBe(UserRole.Guest);
    }

    [Fact]
    public void The_push_queue_matches_the_contract_and_is_consumed_once()
    {
        var topology = RealtimePushSetup.Topology();
        var contract = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "api", "asyncapi.yaml")).ReplaceLineEndings("\n");

        topology.Consumer.ShouldBe("booking");
        topology.Queues.Select(q => q.RoutingKey).ShouldBe(
            [BookingEvents.CreatedRoutingKey, BookingEvents.DatesChangedRoutingKey, BookingEvents.CancelledRoutingKey]);
        topology.Queues.ShouldAllBe(q => q.Name == "booking.realtime-push" && q.Exchange == BookingEvents.Exchange);
        topology.ConsumedQueues.ShouldHaveSingleItem().Name.ShouldBe("booking.realtime-push");
        topology.QueueCount.ShouldBe(1);
        topology.DeadLetterQueue.ShouldBe("booking.dead-letter");

        var block = contract[contract.IndexOf("address: booking.realtime-push", StringComparison.Ordinal)..];
        var end = block.IndexOf("\n  # ", StringComparison.Ordinal);
        block = end > 0 ? block[..end] : block;
        foreach (var key in topology.Queues.Select(q => q.RoutingKey))
        {
            block.ShouldContain($"routingKey: {key}");
        }

        foreach (var (name, value) in topology.WorkQueueArguments())
        {
            block.ShouldContain($"{name}: {value}");
        }
    }

    private static ReadOnlyMemory<byte> Envelope(string eventType, object data, int streamVersion) =>
        JsonSerializer.SerializeToUtf8Bytes(
            new EventEnvelope(Guid.CreateVersion7(), eventType, 1, Now, "corr", null, BookingEvents.Producer, BookingEvents.StreamId(BookingId), streamVersion,
                JsonSerializer.SerializeToElement(data, data.GetType(), Json)),
            Json);

    private static object Data(string eventType)
    {
        var checkIn = new DateOnly(2027, 1, 10);
        var checkOut = new DateOnly(2027, 1, 13);
        return eventType switch
        {
            BookingEvents.Created => new BookingCreatedV1(BookingId, 1, GuestId, 6, "202", "Deluxe", checkIn, checkOut, 3, "Confirmed", 300m, "USD", "Static", null),
            BookingEvents.DatesChanged => new BookingDatesChangedV1(BookingId, 1, GuestId,
                new BookingStayV1(6, "202", "Deluxe", checkIn, checkOut.AddDays(1), 4, 400m),
                new BookingStayV1(6, "202", "Deluxe", checkIn, checkOut, 3, 300m), "USD", "Static", null),
            _ => new BookingCancelledV1(BookingId, 1, GuestId, 6, "Deluxe", checkIn, checkOut, 3, 300m, "USD", Now, null),
        };
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Booking.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
