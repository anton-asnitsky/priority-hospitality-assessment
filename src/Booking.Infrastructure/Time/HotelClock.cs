using Booking.Application.Abstractions;

namespace Booking.Infrastructure.Time;

/// <summary>F-72: each hotel's time zone (<c>Hotels.TimeZone</c>); implemented by <c>HotelDirectory</c>.</summary>
public interface IHotelTimeZones
{
    /// <summary>The hotel's zone; null when the hotel is unknown or the runtime does not know its zone.</summary>
    Task<TimeZoneInfo?> FindTimeZoneAsync(int hotelId, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IHotelClock"/> on a <see cref="TimeProvider"/>: <see cref="Today"/> is the date in the default hotel's
/// IANA time zone (<c>Hotel:TimeZone</c>, D-09). F-72: <see cref="TodayForAsync"/> uses the hotel's own zone
/// (<c>Hotels.TimeZone</c>, through <see cref="IHotelTimeZones"/>), and the default zone for an unknown hotel.
/// </summary>
public sealed class HotelClock(TimeProvider timeProvider, TimeZoneInfo hotelTimeZone, IHotelTimeZones? hotels = null) : IHotelClock
{
    public DateTimeOffset UtcNow => timeProvider.GetUtcNow();

    public DateOnly Today => TodayIn(hotelTimeZone);

    public async ValueTask<DateOnly> TodayForAsync(int hotelId, CancellationToken cancellationToken) =>
        TodayIn(hotels is null ? hotelTimeZone : await hotels.FindTimeZoneAsync(hotelId, cancellationToken) ?? hotelTimeZone);

    private DateOnly TodayIn(TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(UtcNow, zone).DateTime);
}
