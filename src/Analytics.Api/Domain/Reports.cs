namespace Analytics.Api.Domain;

/// <summary>A closed range of hotel days, both ends included (the dashboard's date-range filter).</summary>
public sealed record DayRange(DateOnly From, DateOnly To)
{
    /// <summary>The longest range one request may ask for: a year of days, so a query stays bounded.</summary>
    public const int MaxDays = 366;

    public int Days => To.DayNumber - From.DayNumber + 1;

    public IEnumerable<DateOnly> Each()
    {
        for (var day = From; day <= To; day = day.AddDays(1))
        {
            yield return day;
        }
    }
}

/// <summary>Rooms sold on one night against the sellable rooms of the hotel.</summary>
public sealed record OccupancyDay(DateOnly Date, int RoomsSold, int RoomsAvailable)
{
    /// <summary>Sold / available in percent, one decimal; 0 when no room is sellable.</summary>
    public decimal Percent => RoomsAvailable == 0 ? 0m : Math.Round(100m * RoomsSold / RoomsAvailable, 1, MidpointRounding.AwayFromZero);
}

/// <summary>Bookings created and cancelled on one hotel day.</summary>
public sealed record TrendDay(DateOnly Date, int Created, int Cancelled);

/// <summary>Revenue of the nights in the range, per room type and currency, from bookings that are not cancelled.</summary>
public sealed record RevenueLine(string RoomType, string Currency, int Nights, decimal Revenue);

/// <summary>Pure report arithmetic, kept out of SQL so it is unit-tested.</summary>
public static class ReportMath
{
    /// <summary>
    /// The part of a stay's total that falls on nights inside <paramref name="range"/>: the total spread evenly over its
    /// nights (rates per night are not in the events), rounded to cents.
    /// </summary>
    public static (int Nights, decimal Revenue) NightsInRange(DayRange range, DateOnly checkIn, DateOnly checkOut, int nights, decimal total)
    {
        ArgumentNullException.ThrowIfNull(range);
        var first = checkIn > range.From ? checkIn : range.From;
        var endExclusive = checkOut < range.To.AddDays(1) ? checkOut : range.To.AddDays(1);
        var inRange = endExclusive.DayNumber - first.DayNumber;
        if (inRange <= 0 || nights <= 0)
        {
            return (0, 0m);
        }

        return (inRange, Math.Round(total * inRange / nights, 2, MidpointRounding.AwayFromZero));
    }
}
