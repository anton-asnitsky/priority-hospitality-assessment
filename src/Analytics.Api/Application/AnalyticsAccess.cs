namespace Analytics.Api.Application;

/// <summary>The signed-in caller as the reports need it: role and, for Staff, the hotels they work at.</summary>
public sealed record AnalyticsCaller(string Role, IReadOnlyList<int> HotelIds)
{
    public const string Staff = "Staff";
    public const string Admin = "Admin";
}

/// <summary>
/// ADR 0014 section 3, row "Analytics (F-68)": Staff read the hotels in their <c>hotel_ids</c>, Admin every hotel,
/// Guests nothing. F-72 (closes RR-28): booking-api issues <c>hotel_ids</c> to every Staff user, so a Staff token
/// without the claim reads nothing instead of hotel 1.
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
            AnalyticsCaller.Staff => caller.HotelIds.Contains(hotelId),
            _ => false,
        };
    }

    /// <summary>The hotel of a report that names none: a Staff member's first hotel, otherwise the Grand Hotel.</summary>
    public static int DefaultHotelFor(AnalyticsCaller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.Role == AnalyticsCaller.Staff && caller.HotelIds is [var first, ..] && first > 0 ? first : DefaultHotelId;
    }
}
