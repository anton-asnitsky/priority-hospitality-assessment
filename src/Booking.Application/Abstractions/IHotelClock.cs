namespace Booking.Application.Abstractions;

/// <summary>
/// Current time for use cases. <see cref="Today"/> is the calendar date in the default hotel's time zone, the
/// "today" that stay dates are checked against so that the SPA and the API agree (D-09). F-72: a use case that
/// knows its hotel asks <see cref="TodayForAsync"/>, the date in that hotel's zone (<c>Hotels.TimeZone</c>).
/// </summary>
public interface IHotelClock
{
    DateTimeOffset UtcNow { get; }

    DateOnly Today { get; }

    /// <summary>Today in the hotel's time zone; <see cref="Today"/> when the hotel is unknown.</summary>
    ValueTask<DateOnly> TodayForAsync(int hotelId, CancellationToken cancellationToken) => ValueTask.FromResult(Today);
}
