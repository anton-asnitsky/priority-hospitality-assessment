namespace Booking.Application.Security;

/// <summary>
/// Resource ownership rule (ADR 0014 section 3, D-04): a guest reaches only their own guest record
/// and bookings; staff (single hotel until F-72) and admins reach all. Use cases call this with the
/// loaded resource's guest id and answer 403 when it is false (404 stays for unknown ids).
/// </summary>
public static class GuestAccess
{
    public static bool CanAccess(ICurrentUser user, Guid ownerGuestId)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!user.IsAuthenticated)
        {
            return false;
        }

        return user.Role switch
        {
            UserRole.Admin or UserRole.Staff => true,
            UserRole.Guest => user.GuestId is { } own && own == ownerGuestId,
            _ => false,
        };
    }
}
