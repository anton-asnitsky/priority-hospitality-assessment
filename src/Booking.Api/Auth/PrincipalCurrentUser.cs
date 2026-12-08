using System.Security.Claims;
using Booking.Application.Security;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Booking.Api.Auth;

/// <summary>
/// <see cref="ICurrentUser"/> from a validated principal, for code that has no current HTTP request, such as a SignalR
/// hub (whose <c>Context.User</c> is the principal of the connection, F-66). Same rules as <see cref="HttpCurrentUser"/>.
/// </summary>
internal sealed class PrincipalCurrentUser(ClaimsPrincipal? principal) : ICurrentUser
{
    public bool IsAuthenticated => principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId => GuidClaim(JwtRegisteredClaimNames.Sub);

    public UserRole? Role =>
        IsAuthenticated && Enum.TryParse<UserRole>(principal!.FindFirst(AuthClaims.Role)?.Value, ignoreCase: false, out var role) ? role : null;

    public Guid? GuestId => Role == UserRole.Guest ? GuidClaim(AuthClaims.GuestId) : null;

    public IReadOnlyList<int> HotelIds => Role == UserRole.Staff
        ? AuthClaims.ParseHotelIds(principal!.FindAll(AuthClaims.HotelIds).Select(c => c.Value))
        : [];

    private Guid? GuidClaim(string type) =>
        IsAuthenticated && Guid.TryParse(principal!.FindFirst(type)?.Value, out var value) ? value : null;
}
