namespace Booking.Domain.Hotels;

/// <summary>
/// A property of the group (F-72, B-10). Reference data seeded by migrations, like rooms: a new hotel is a new
/// migration. <see cref="TimeZone"/> is the IANA zone of the hotel's calendar, the "today" that stay dates are
/// checked against (D-09).
/// </summary>
public sealed class Hotel
{
    /// <summary>The Grand Hotel: the hotel of every request that names none, so mandatory behaviour is unchanged.</summary>
    public const int DefaultId = 1;

    public const int NameMaxLength = 100;

    public const int CityMaxLength = 60;

    public const int TimeZoneMaxLength = 64;

    private Hotel()
    {
        Name = string.Empty;
        City = string.Empty;
        TimeZone = string.Empty;
    }

    public Hotel(int id, string name, string city, string timeZone)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(city);
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZone);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, NameMaxLength, nameof(name));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(city.Length, CityMaxLength, nameof(city));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timeZone.Length, TimeZoneMaxLength, nameof(timeZone));

        Id = id;
        Name = name;
        City = city;
        TimeZone = timeZone;
    }

    public int Id { get; private set; }

    public string Name { get; private set; }

    public string City { get; private set; }

    /// <summary>IANA time zone id, e.g. <c>Asia/Jerusalem</c>.</summary>
    public string TimeZone { get; private set; }
}
