using Booking.Api.Auth;
using Booking.Application.Security;
using Booking.Domain.Rooms;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Booking.Api.Realtime;

/// <summary>Messages the server sends; clients invoke nothing (threat T-23).</summary>
public interface IBookingsClient
{
    Task BookingStatusChanged(BookingStatusChangedMessage message);
}

/// <summary>
/// <c>BookingStatusChanged</c> (docs/api/README.md, frontend.md section 6): a signal, not data. Clients invalidate the
/// booking and the guest's history and re-read them through the REST API, which applies the ownership rule again.
/// </summary>
public sealed record BookingStatusChangedMessage(Guid BookingId, string Status, int Version);

/// <summary>
/// F-66 (B-13) <c>/hubs/bookings</c>. Any signed-in role may connect; the server alone puts the connection in its group
/// from the validated token on connect (ADR 0014 section 5, T-23): a guest joins <c>guest:{guest_id}</c> only, Staff
/// <c>staff:{hotelId}</c> of their hotel (the single hotel until F-72 adds <c>hotel_ids</c>), Admin <c>staff:all</c>.
/// The hub has no methods a client can call, so a client can never name a group or another guest.
/// </summary>
[Authorize(Policy = AuthPolicies.GuestOrAbove)]
public sealed class BookingsHub : Hub<IBookingsClient>
{
    public const string Path = "/hubs/bookings";

    public const string AllHotelsGroup = "staff:all";

    public static string GuestGroup(Guid guestId) => $"guest:{guestId}";

    public static string StaffGroup(int hotelId) => $"staff:{hotelId}";

    public override async Task OnConnectedAsync()
    {
        // Context.User is the connection's validated principal; there is no current HTTP request in a hub.
        var group = GroupOf(new PrincipalCurrentUser(Context.User));
        if (group is null)
        {
            // A Guest token without a guest id: nothing this connection may receive.
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, group, Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }

    /// <summary>The one group a caller's connection belongs to, from claims only.</summary>
    public static string? GroupOf(ICurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Role switch
        {
            UserRole.Guest when user.GuestId is { } guestId => GuestGroup(guestId),
            UserRole.Staff => StaffGroup(Room.DefaultHotelId),
            UserRole.Admin => AllHotelsGroup,
            _ => null,
        };
    }
}
