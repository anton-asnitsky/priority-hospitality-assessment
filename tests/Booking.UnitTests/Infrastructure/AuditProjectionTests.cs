using System.Text.Json;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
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
    public void Unknown_events_are_not_silently_dropped()
    {
        Should.Throw<NotSupportedException>(() => AuditProjection.ToEntry(new UnknownEvent(Now), null, null));
    }

    private sealed record UnknownEvent(DateTimeOffset OccurredAt) : IDomainEvent;
}
