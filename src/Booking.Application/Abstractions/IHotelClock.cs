namespace Booking.Application.Abstractions;

/// <summary>
/// Current time for use cases. <see cref="Today"/> is the calendar date in the hotel's time zone, the
/// "today" that stay dates are checked against so that the SPA and the API agree (D-09).
/// </summary>
public interface IHotelClock
{
    DateTimeOffset UtcNow { get; }

    DateOnly Today { get; }
}
