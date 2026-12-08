using Analytics.Api.Domain;

namespace Analytics.Api.Application;

/// <summary>A request the reports refuse (bad range); <see cref="Errors"/> maps a parameter to its message and code.</summary>
public sealed class ReportValidationException(IReadOnlyDictionary<string, (string Message, string Code)> errors)
    : Exception("One or more validation errors occurred.")
{
    public IReadOnlyDictionary<string, (string Message, string Code)> Errors { get; } = errors;
}

/// <summary>The caller may not read this hotel's figures (403).</summary>
public sealed class ReportForbiddenException() : Exception("The caller may not read this hotel's analytics.");

/// <summary><c>Analytics:*</c>: the hotel's time zone, which decides on which day a booking or cancellation counts.</summary>
public sealed class AnalyticsOptions
{
    public const string SectionName = "Analytics";

    /// <summary>IANA id, the same as booking-api's <c>Hotel:TimeZone</c>.</summary>
    public string TimeZone { get; set; } = "Asia/Jerusalem";
}

/// <summary>
/// F-68 use cases: occupancy per night, bookings and cancellations per day, revenue by room type, for one hotel and a
/// date range. Checks the range and the caller's access first, then computes from the projection.
/// </summary>
public sealed class GetReports(IAnalyticsReader reader, TimeZoneInfo hotelZone)
{
    public async Task<IReadOnlyList<OccupancyDay>> OccupancyAsync(AnalyticsCaller caller, int hotelId, DayRange range, CancellationToken cancellationToken)
    {
        Authorize(caller, hotelId, range);
        var sellable = await reader.CountSellableRoomsAsync(hotelId, cancellationToken);
        var stays = await reader.ListActiveStaysAsync(hotelId, range, cancellationToken);
        var sold = range.Each().ToDictionary(day => day, _ => 0);
        foreach (var stay in stays)
        {
            var first = stay.CheckIn > range.From ? stay.CheckIn : range.From;
            for (var night = first; night < stay.CheckOut && night <= range.To; night = night.AddDays(1))
            {
                sold[night]++;
            }
        }

        return [.. sold.Select(pair => new OccupancyDay(pair.Key, pair.Value, sellable))];
    }

    public async Task<IReadOnlyList<TrendDay>> TrendAsync(AnalyticsCaller caller, int hotelId, DayRange range, CancellationToken cancellationToken)
    {
        Authorize(caller, hotelId, range);
        var start = StartOf(range.From);
        var end = StartOf(range.To.AddDays(1));
        var times = await reader.ListEventTimesAsync(hotelId, start, end, cancellationToken);
        var created = range.Each().ToDictionary(day => day, _ => 0);
        var cancelled = range.Each().ToDictionary(day => day, _ => 0);
        foreach (var row in times)
        {
            Count(created, row.BookedAt, start, end);
            Count(cancelled, row.CancelledAt, start, end);
        }

        return [.. range.Each().Select(day => new TrendDay(day, created[day], cancelled[day]))];
    }

    public async Task<IReadOnlyList<RevenueLine>> RevenueAsync(AnalyticsCaller caller, int hotelId, DayRange range, CancellationToken cancellationToken)
    {
        Authorize(caller, hotelId, range);
        var stays = await reader.ListActiveStaysAsync(hotelId, range, cancellationToken);
        var lines = stays
            .Select(stay => (stay.RoomType, stay.Currency, Part: ReportMath.NightsInRange(range, stay.CheckIn, stay.CheckOut, stay.Nights, stay.TotalAmount)))
            .Where(x => x.Part.Nights > 0)
            .GroupBy(x => (x.RoomType, x.Currency))
            .ToDictionary(g => g.Key, g => new RevenueLine(g.Key.RoomType, g.Key.Currency, g.Sum(x => x.Part.Nights), g.Sum(x => x.Part.Revenue)));

        // Every room type is listed, so the chart keeps its categories when a type sold nothing.
        var currencies = lines.Keys.Select(k => k.Currency).Distinct(StringComparer.Ordinal).DefaultIfEmpty("USD").ToList();
        return [.. from currency in currencies
                   from type in RoomTypes.All
                   select lines.TryGetValue((type, currency), out var line) ? line : new RevenueLine(type, currency, 0, 0m)];
    }

    private static void Authorize(AnalyticsCaller caller, int hotelId, DayRange range)
    {
        var errors = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        if (hotelId < 1)
        {
            errors["hotelId"] = ("Hotel id must be 1 or more.", "invalid_value");
        }

        if (range.To < range.From)
        {
            errors["to"] = ("The end date must not be before the start date.", "range_invalid");
        }
        else if (range.Days > DayRange.MaxDays)
        {
            errors["to"] = ($"The range may span at most {DayRange.MaxDays} days.", "range_too_long");
        }

        if (errors.Count > 0)
        {
            throw new ReportValidationException(errors);
        }

        if (!AnalyticsAccess.CanRead(caller, hotelId))
        {
            throw new ReportForbiddenException();
        }
    }

    private DateTimeOffset StartOf(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(Adjust(local), hotelZone), TimeSpan.Zero);
    }

    /// <summary>Midnight may not exist on a spring-forward day; the first valid minute then starts the day.</summary>
    private DateTime Adjust(DateTime local)
    {
        while (hotelZone.IsInvalidTime(local))
        {
            local = local.AddMinutes(30);
        }

        return local;
    }

    private void Count(Dictionary<DateOnly, int> days, DateTimeOffset? at, DateTimeOffset start, DateTimeOffset end)
    {
        if (at is not { } instant || instant < start || instant >= end)
        {
            return;
        }

        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, hotelZone).DateTime);
        if (days.TryGetValue(day, out var count))
        {
            days[day] = count + 1;
        }
    }
}
