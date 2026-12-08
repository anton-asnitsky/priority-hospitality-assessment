namespace Booking.Infrastructure.Guests;

/// <summary>
/// F-62, ADR 0015: tombstone of an erased guest (id and time only). Kept as long as backups exist, so a restore can
/// re-apply the erasure before the database goes live; also the token deny-list of erased guests. booking_app may
/// SELECT and INSERT only.
/// </summary>
public sealed class ErasedGuest
{
    public Guid GuestId { get; set; }

    public DateTimeOffset ErasedAt { get; set; }
}
