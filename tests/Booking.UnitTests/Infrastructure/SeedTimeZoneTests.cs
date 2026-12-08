using System.Text.Json;
using Booking.Infrastructure.Persistence;

namespace Booking.UnitTests.Infrastructure;

/// <summary>
/// F-72 (RR-40): analytics-api and loyalty-api use one configured zone for hotel days, so every seeded hotel must be in
/// that zone, and booking-api's default, and the runtime must know it (a typo would silently fall back).
/// </summary>
public class SeedTimeZoneTests
{
    [Theory]
    [InlineData("src/Booking.Api/appsettings.json", "Hotel")]
    [InlineData("src/Analytics.Api/appsettings.json", "Analytics")]
    [InlineData("src/Loyalty.Api/appsettings.json", "Loyalty")]
    public void Every_seeded_hotel_is_in_the_configured_zone_of_each_service(string settings, string section)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), settings)));
        var zone = json.RootElement.GetProperty(section).GetProperty("TimeZone").GetString();

        SeedData.Hotels.ShouldAllBe(hotel => hotel.TimeZone == zone);
        SeedData.Hotels.Where(hotel => !TimeZoneInfo.TryFindSystemTimeZoneById(hotel.TimeZone, out _)).ShouldBeEmpty();
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Booking.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Booking.slnx not found above the test output.");
    }
}
