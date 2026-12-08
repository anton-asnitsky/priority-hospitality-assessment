namespace Booking.Application.Security;

/// <summary>
/// Resource ownership rule (ADR 0014 section 3, D-04): a guest reaches only their own guest record and bookings;
/// admins reach all. F-72: Staff reach the bookings of the hotels in their <c>hotel_ids</c> claim
/// (<see cref="ICurrentUser.HotelIds"/>); a Staff token without hotels reaches none. Use cases call this with the loaded
/// resource and answer 403 when it is false (404 stays for unknown ids).
/// </summary>
public static class GuestAccess
{
    /// <summary>
    /// A guest-level resource (a guest's booking list). Staff with at least one hotel may ask; what they then see is
    /// limited by <see cref="HotelScope"/>.
    /// </summary>
    public static bool CanAccess(ICurrentUser user, Guid ownerGuestId)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!user.IsAuthenticated)
        {
            return false;
        }

        return user.Role switch
        {
            UserRole.Admin => true,
            UserRole.Staff => user.HotelIds.Count > 0,
            UserRole.Guest => user.GuestId is { } own && own == ownerGuestId,
            _ => false,
        };
    }

    /// <summary>One booking: its guest, an Admin, or Staff of the booking's hotel (F-72, T-19).</summary>
    public static bool CanAccessBooking(ICurrentUser user, Guid ownerGuestId, int hotelId)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Role == UserRole.Staff ? user.IsAuthenticated && WorksAt(user, hotelId) : CanAccess(user, ownerGuestId);
    }

    /// <summary>True for an Admin, and for Staff whose <c>hotel_ids</c> include the hotel.</summary>
    public static bool WorksAt(ICurrentUser user, int hotelId)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.IsAuthenticated && user.Role switch
        {
            UserRole.Admin => true,
            UserRole.Staff => user.HotelIds.Contains(hotelId),
            _ => false,
        };
    }

    /// <summary>The hotels whose data the caller may list: Staff's own hotels; null (every hotel) for others.</summary>
    public static IReadOnlyCollection<int>? HotelScope(ICurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Role == UserRole.Staff ? user.HotelIds : null;
    }
}
