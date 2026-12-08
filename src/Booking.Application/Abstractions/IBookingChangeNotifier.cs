namespace Booking.Application.Abstractions;

/// <summary>
/// F-66 (B-13, frontend.md section 6): a committed change of one booking, as the real-time push carries it. A signal,
/// not data: ids, status and the stream version only, so a client re-reads the booking through the authorised API.
/// </summary>
/// <param name="BookingId">The booking that changed.</param>
/// <param name="GuestId">Its owner; selects the <c>guest:{id}</c> group. Never sent to clients.</param>
/// <param name="HotelId">Its hotel; selects the <c>staff:{id}</c> group. Never sent to clients.</param>
/// <param name="Status">The status after the change (<c>Confirmed</c>, <c>Cancelled</c>).</param>
/// <param name="Version">The booking's event-stream version after the change (F-54), so a client can ignore old news.</param>
public sealed record BookingChange(Guid BookingId, Guid GuestId, int HotelId, string Status, int Version);

/// <summary>
/// Pushes committed booking changes to connected clients (ADR 0014 section 5, threat T-23). Best effort: a failed push
/// never fails the change, and clients re-fetch on reconnect, so a missed push heals itself.
/// </summary>
public interface IBookingChangeNotifier
{
    Task NotifyAsync(IReadOnlyList<BookingChange> changes, CancellationToken cancellationToken);
}
