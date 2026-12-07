using Booking.Application.Abstractions;

namespace Booking.Infrastructure.Time;

/// <summary>
/// <see cref="IHotelClock"/> on a <see cref="TimeProvider"/>: <see cref="Today"/> is the date in the hotel's
/// IANA time zone (<c>Hotel:TimeZone</c>, D-09; <c>Hotels.TimeZone</c> from M7).
/// </summary>
public sealed class HotelClock(TimeProvider timeProvider, TimeZoneInfo hotelTimeZone) : IHotelClock
{
    public DateTimeOffset UtcNow => timeProvider.GetUtcNow();

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(UtcNow, hotelTimeZone).DateTime);
}
