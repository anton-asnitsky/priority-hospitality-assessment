namespace Booking.Application.Security;

/// <summary>
/// The authenticated caller, as the use cases see it (ADR 0014). Implemented in Booking.Api from
/// the validated JWT; the application layer never touches HTTP or claims directly.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>Stable user id (<c>sub</c>), the actor recorded in the audit log.</summary>
    Guid? UserId { get; }

    UserRole? Role { get; }

    /// <summary>The caller's own guest id (<c>guest_id</c>); Guest role only.</summary>
    Guid? GuestId { get; }

    /// <summary>
    /// F-72: the hotels a Staff member works at (<c>hotel_ids</c>); empty for other roles and for a Staff token without
    /// the claim or with a malformed one (which then reaches no hotel).
    /// </summary>
    IReadOnlyList<int> HotelIds => [];
}

/// <summary>One role per demo user (ADR 0014 section 2).</summary>
public enum UserRole
{
    Guest,
    Staff,
    Admin,
}
