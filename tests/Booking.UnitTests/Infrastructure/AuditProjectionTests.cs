using System.Text.Json;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using Booking.Domain.Guests;
using Booking.Infrastructure.Auditing;

namespace Booking.UnitTests.Infrastructure;

public class AuditProjectionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Booking_created_becomes_a_created_row_without_personal_data()
    {
        var bookingId = Guid.CreateVersion7();
        var guestId = Guid.CreateVersion7();
        var created = new BookingCreated(bookingId, guestId, 6, new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 13), 300m, Now);

        var entry = AuditProjection.ToEntry(created, "user-1", "trace-1");

        entry.Action.ShouldBe("Created");
        entry.EntityType.ShouldBe("Booking");
        entry.EntityId.ShouldBe(bookingId.ToString());
        entry.UserId.ShouldBe("user-1");
        entry.CorrelationId.ShouldBe("trace-1");
        entry.Timestamp.ShouldBe(Now);
        using var changes = JsonDocument.Parse(entry.Changes!);
        changes.RootElement.EnumerateObject().Select(p => p.Name)
            .ShouldBe(["guestId", "roomId", "checkIn", "checkOut", "totalAmount"]);
        changes.RootElement.GetProperty("guestId").GetGuid().ShouldBe(guestId);
        changes.RootElement.GetProperty("checkIn").GetString().ShouldBe("2027-01-10");
        changes.RootElement.GetProperty("totalAmount").GetDecimal().ShouldBe(300m);
    }

    [Fact]
    public void Guest_erased_records_the_field_names_and_the_role_only()
    {
        var guestId = Guid.CreateVersion7();

        var entry = AuditProjection.ToEntry(new GuestErased(guestId, Now, "Admin"), "user-1", "trace-1");

        entry.Action.ShouldBe("Erased");
        entry.EntityType.ShouldBe("Guest");
        entry.EntityId.ShouldBe(guestId.ToString());
        entry.Timestamp.ShouldBe(Now);
        using var changes = JsonDocument.Parse(entry.Changes!);
        changes.RootElement.GetProperty("anonymised").EnumerateArray().Select(e => e.GetString())
            .ShouldBe(["firstName", "lastName", "email", "phone"]);
        changes.RootElement.GetProperty("requestedByRole").GetString().ShouldBe("Admin");
    }

    [Fact]
    public void Booking_updated_records_only_the_changed_fields_as_from_and_to()
    {
        var bookingId = Guid.CreateVersion7();
        var updated = new BookingUpdated(
            bookingId,
            Guid.CreateVersion7(),
            new BookingStay(6, new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 13), 300m),
            new BookingStay(6, new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 14), 400m),
            Now);

        var entry = AuditProjection.ToEntry(updated, "user-1", null);

        entry.Action.ShouldBe("Updated");
        entry.EntityId.ShouldBe(bookingId.ToString());
        using var changes = JsonDocument.Parse(entry.Changes!);
        changes.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(["checkOut", "totalAmount"]);
        changes.RootElement.GetProperty("checkOut").GetProperty("from").GetString().ShouldBe("2027-01-13");
        changes.RootElement.GetProperty("checkOut").GetProperty("to").GetString().ShouldBe("2027-01-14");
        changes.RootElement.GetProperty("totalAmount").GetProperty("to").GetDecimal().ShouldBe(400m);
    }

    [Fact]
    public void Booking_cancelled_records_the_status_change()
    {
        var bookingId = Guid.CreateVersion7();
        var cancelled = new BookingCancelled(bookingId, Guid.CreateVersion7(), 6, new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 13), Now);

        var entry = AuditProjection.ToEntry(cancelled, "user-1", null);

        entry.Action.ShouldBe("Cancelled");
        entry.EntityId.ShouldBe(bookingId.ToString());
        entry.Timestamp.ShouldBe(Now);
        entry.Changes.ShouldBe("""{"status":{"from":"Confirmed","to":"Cancelled"}}""");
    }

    [Fact]
    public void Unknown_events_are_not_silently_dropped()
    {
        Should.Throw<NotSupportedException>(() => AuditProjection.ToEntry(new UnknownEvent(Now), null, null));
    }

    private sealed record UnknownEvent(DateTimeOffset OccurredAt) : IDomainEvent;
}
