using Booking.Application.Hotels;
using Booking.Infrastructure.Persistence;
using Booking.Infrastructure.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Booking.Infrastructure.Hotels;

/// <summary>
/// <see cref="IHotelDirectory"/> over <c>Hotels</c> (F-72), kept in memory for <see cref="TimeToLive"/>: hotels are
/// reference data that change only with a migration, and every search and booking asks for its hotel. A singleton,
/// so it opens a scope per load. A failed load is not cached; the caller sees the database error.
/// </summary>
public sealed partial class HotelDirectory(IServiceScopeFactory scopes, TimeProvider timeProvider, ILogger<HotelDirectory> logger)
    : IHotelDirectory, IHotelTimeZones, IDisposable
{
    public static readonly TimeSpan TimeToLive = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Snapshot? _snapshot;

    public async Task<IReadOnlyList<HotelDto>> ListAsync(CancellationToken cancellationToken) =>
        (await GetAsync(cancellationToken)).Hotels;

    public async Task<TimeZoneInfo?> FindTimeZoneAsync(int hotelId, CancellationToken cancellationToken) =>
        (await GetAsync(cancellationToken)).Zones.GetValueOrDefault(hotelId);

    public void Dispose() => _gate.Dispose();

    private async Task<Snapshot> GetAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (Volatile.Read(ref _snapshot) is { } current && current.ExpiresAt > now)
        {
            return current;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_snapshot is { } loaded && loaded.ExpiresAt > now)
            {
                return loaded;
            }

            var fresh = await LoadAsync(now, cancellationToken);
            Volatile.Write(ref _snapshot, fresh);
            return fresh;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Snapshot> LoadAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var hotels = await db.Hotels.AsNoTracking()
            .OrderBy(h => h.Id)
            .Select(h => new HotelDto(h.Id, h.Name, h.City, h.TimeZone))
            .ToListAsync(cancellationToken);

        var zones = new Dictionary<int, TimeZoneInfo>();
        foreach (var hotel in hotels)
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(hotel.TimeZone, out var zone))
            {
                zones[hotel.Id] = zone;
            }
            else
            {
                // The clock then uses the default zone (Hotel:TimeZone) for this hotel; fix the row with a migration.
                LogUnknownZone(logger, hotel.Id, hotel.TimeZone);
            }
        }

        return new Snapshot(hotels, zones, now + TimeToLive);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Hotel {HotelId} has time zone {TimeZone}, which this runtime does not know; using the default zone")]
    private static partial void LogUnknownZone(ILogger logger, int hotelId, string timeZone);

    private sealed record Snapshot(IReadOnlyList<HotelDto> Hotels, IReadOnlyDictionary<int, TimeZoneInfo> Zones, DateTimeOffset ExpiresAt);
}
