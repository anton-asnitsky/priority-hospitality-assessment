using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace Booking.Api.Auth;

/// <summary>
/// Second half of the <c>auth-token</c> policy (ADR 0016): 5 attempts per window per username, on top of
/// the per-IP limit of the rate-limiting middleware. The username is only known after model binding,
/// so the controller asks this limiter directly.
/// </summary>
public sealed class UsernameRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public UsernameRateLimiter(IOptions<AuthTokenRateLimitOptions> options)
    {
        var limits = options.Value;
        _limiter = PartitionedRateLimiter.Create<string, string>(username =>
            RateLimitPartition.GetFixedWindowLimiter(username, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limits.PermitLimit,
                Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                QueueLimit = 0,
            }));
    }

    /// <summary>Takes one attempt for the partition (see <see cref="TokenIssuer.RateLimitPartition"/>); false when the window is used up.</summary>
    public bool TryAcquire(string partition, out TimeSpan? retryAfter)
    {
        using var lease = _limiter.AttemptAcquire(partition);
        retryAfter = lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : null;
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
