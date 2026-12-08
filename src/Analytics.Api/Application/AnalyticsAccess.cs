namespace Analytics.Api.Application;

/// <summary>The signed-in caller as the reports need it: role and, for Staff, the hotels they work at.</summary>
public sealed record AnalyticsCaller(string Role, IReadOnlyList<int> HotelIds)
{
    public const string Staff = "Staff";
    public const string Admin = "Admin";
}

/// <summary>
/// ADR 0014 section 3, row "Analytics (F-68)": Staff read their own hotel, Admin every hotel, Guests nothing. Staff
/// tokens carry no <c>hotel_ids</c> until F-72; until then a Staff caller works at the single hotel
/// (<see cref="DefaultHotelId"/>), as booking-api and its SignalR groups assume.
/// </summary>
public static class AnalyticsAccess
{
    public const int DefaultHotelId = 1;

    public static bool CanRead(AnalyticsCaller caller, int hotelId)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.Role switch
        {
            AnalyticsCaller.Admin => true,
            AnalyticsCaller.Staff => (caller.HotelIds.Count == 0 ? [DefaultHotelId] : caller.HotelIds).Contains(hotelId),
            _ => false,
        };
    }
}
