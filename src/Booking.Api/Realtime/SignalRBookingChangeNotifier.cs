using Booking.Application.Abstractions;
using Microsoft.AspNetCore.SignalR;

namespace Booking.Api.Realtime;

/// <summary>
/// Sends each committed change to the owner guest's group, the hotel's staff group and the admins (F-66). Best effort:
/// a failure is logged and swallowed, because the change itself is already committed and clients re-fetch on reconnect.
/// </summary>
internal sealed partial class SignalRBookingChangeNotifier(
    IHubContext<BookingsHub, IBookingsClient> hub,
    ILogger<SignalRBookingChangeNotifier> logger) : IBookingChangeNotifier
{
    public async Task NotifyAsync(IReadOnlyList<BookingChange> changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(changes);
        foreach (var change in changes)
        {
            try
            {
                // Every connection is in exactly one group, so nobody receives a change twice.
                await hub.Clients
                    .Groups(BookingsHub.GuestGroup(change.GuestId), BookingsHub.StaffGroup(change.HotelId), BookingsHub.AllHotelsGroup)
                    .BookingStatusChanged(new BookingStatusChangedMessage(change.BookingId, change.Status, change.Version));
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                LogPushFailed(logger, change.BookingId, ex.GetType().Name);
            }
        }
    }

    [LoggerMessage(EventId = 6602, Level = LogLevel.Warning, Message = "Real-time push of booking {BookingId} failed ({ExceptionType}); clients catch up on reconnect")]
    private static partial void LogPushFailed(ILogger logger, Guid bookingId, string exceptionType);
}
