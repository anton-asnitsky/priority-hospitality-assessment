using Booking.Application.Guests;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.Infrastructure.Guests;

/// <summary>
/// F-62 token deny-list (ADR 0015 step 4) over the <c>ErasedGuests</c> tombstones. An erased guest stays erased, so a
/// "yes" is cached for the token lifetime; a "no" only briefly (<see cref="NotErasedTtl"/>), which bounds how long
/// another instance keeps accepting the token of a guest erased elsewhere. An erasure on this instance is known at once.
/// </summary>
internal sealed class ErasedGuestsRegistry(IServiceScopeFactory scopes) : IErasedGuests, IDisposable
{
    public static readonly TimeSpan NotErasedTtl = TimeSpan.FromSeconds(10);

    /// <summary>Longer than any token lives (<c>Jwt:LifetimeMinutes</c>), so a cached "erased" outlasts the token.</summary>
    public static readonly TimeSpan ErasedTtl = TimeSpan.FromMinutes(125);

    /// <summary>Its own bounded cache: a flood of distinct guest ids cannot grow memory or evict other caches.</summary>
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 50_000 });

    public void Dispose() => _cache.Dispose();

    public async Task<bool> IsErasedAsync(Guid guestId, CancellationToken cancellationToken)
    {
        if (_cache.TryGetValue(Key(guestId), out bool erased))
        {
            return erased;
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        erased = await db.ErasedGuests.AsNoTracking().AnyAsync(t => t.GuestId == guestId, cancellationToken);
        // An erasure on this instance may have marked the guest while this read ran: never replace "erased" by "not".
        if (!erased && _cache.TryGetValue(Key(guestId), out bool marked) && marked)
        {
            return true;
        }

        _cache.Set(Key(guestId), erased, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = erased ? ErasedTtl : NotErasedTtl,
            Size = 1,
        });
        return erased;
    }

    public void MarkErased(Guid guestId) =>
        _cache.Set(Key(guestId), true, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = ErasedTtl, Size = 1 });

    private static string Key(Guid guestId) => $"erased-guest:{guestId:N}";
}
