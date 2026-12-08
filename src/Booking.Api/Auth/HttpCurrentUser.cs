using Booking.Application.Security;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Booking.Api.Auth;

/// <summary><see cref="ICurrentUser"/> from the validated JWT of the current request.</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public bool IsAuthenticated => accessor.HttpContext?.User.Identity?.IsAuthenticated == true;

    public Guid? UserId => GuidClaim(JwtRegisteredClaimNames.Sub);

    public UserRole? Role =>
        IsAuthenticated && Enum.TryParse<UserRole>(Claim(AuthClaims.Role), ignoreCase: false, out var role) ? role : null;

    public Guid? GuestId => Role == UserRole.Guest ? GuidClaim(AuthClaims.GuestId) : null;

    public IReadOnlyList<int> HotelIds => Role == UserRole.Staff
        ? AuthClaims.ParseHotelIds(accessor.HttpContext!.User.FindAll(AuthClaims.HotelIds).Select(c => c.Value))
        : [];

    private string? Claim(string type) => accessor.HttpContext?.User.FindFirst(type)?.Value;

    private Guid? GuidClaim(string type) =>
        IsAuthenticated && Guid.TryParse(Claim(type), out var value) ? value : null;
}
