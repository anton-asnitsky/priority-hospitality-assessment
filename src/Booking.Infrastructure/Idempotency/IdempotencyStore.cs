using System.Text.Json;
using System.Text.Json.Serialization;
using Booking.Application.Bookings;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Booking.Infrastructure.Idempotency;

/// <summary>EF Core adapter of <see cref="IIdempotencyStore"/> on the request's <see cref="BookingDbContext"/>.</summary>
public sealed class IdempotencyStore(BookingDbContext db, TimeProvider time) : IIdempotencyStore
{
    /// <summary>How long a key protects a retry (services.md 8.2).</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task<IdempotentBooking?> FindAsync(Guid userId, Guid key, CancellationToken cancellationToken)
    {
        // No tracking: after a failed save the context still holds our own Added row, which must not count as committed.
        var entry = await db.Set<IdempotencyKey>().AsNoTracking()
            .SingleOrDefaultAsync(k => k.UserId == userId && k.Key == key, cancellationToken);
        if (entry is null)
        {
            return null;
        }

        var now = time.GetUtcNow();
        if (entry.ExpiresAt <= now)
        {
            // Expired but not cleaned up yet: free the key for this request.
            await db.Set<IdempotencyKey>()
                .Where(k => k.UserId == userId && k.Key == key && k.ExpiresAt <= now)
                .ExecuteDeleteAsync(cancellationToken);
            return null;
        }

        return new IdempotentBooking(entry.RequestHash, JsonSerializer.Deserialize<BookingDto>(entry.ResponseBody, Json)!);
    }

    public void Remember(Guid userId, Guid key, string requestHash, BookingDto booking)
    {
        var now = time.GetUtcNow();
        db.Add(new IdempotencyKey
        {
            UserId = userId,
            Key = key,
            RequestHash = requestHash,
            ResponseStatus = 201,
            ResponseBody = JsonSerializer.Serialize(booking, Json),
            CreatedAt = now,
            ExpiresAt = now + Lifetime,
        });
    }
}
