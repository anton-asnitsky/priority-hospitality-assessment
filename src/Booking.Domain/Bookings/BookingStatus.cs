namespace Booking.Domain.Bookings;

/// <summary>Booking lifecycle (R-13). Stored as text; only <see cref="Cancelled"/> frees the room's nights.</summary>
public enum BookingStatus
{
    Confirmed,
    Cancelled,
    CheckedIn,
    CheckedOut,
}
