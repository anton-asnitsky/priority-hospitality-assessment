namespace Booking.Infrastructure.Idempotency;

/// <summary>
/// D-08 (services.md 8.2): the stored response of one <c>POST /api/bookings</c> under an <c>Idempotency-Key</c>,
/// per user, for 24 h. Written in the booking's transaction. <see cref="ResponseBody"/> is the booking as returned to
/// its owner (ids, room, dates, amounts; no name or e-mail).
/// </summary>
public sealed class IdempotencyKey
{
    /// <summary>The caller's <c>sub</c>: keys of different users never collide.</summary>
    public Guid UserId { get; set; }

    public Guid Key { get; set; }

    /// <summary>SHA-256 (hex) of the request fields; a different hash under the same key is a 422.</summary>
    public required string RequestHash { get; set; }

    public int ResponseStatus { get; set; }

    public required string ResponseBody { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}
