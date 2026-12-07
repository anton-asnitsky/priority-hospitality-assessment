namespace Booking.Application.Bookings;

/// <summary>A booking created earlier under an <c>Idempotency-Key</c>, and the hash of the request that created it.</summary>
public sealed record IdempotentBooking(string RequestHash, BookingDto Booking);

/// <summary>
/// D-08 (services.md 8.2): remembers the response of <c>POST /api/bookings</c> per user and <c>Idempotency-Key</c> for
/// 24 h. <see cref="Remember"/> joins the booking's unit of work, so the key exists exactly when the booking does.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>The committed, unexpired entry; never one added in the current unit of work.</summary>
    Task<IdempotentBooking?> FindAsync(Guid userId, Guid key, CancellationToken cancellationToken);

    void Remember(Guid userId, Guid key, string requestHash, BookingDto booking);
}
