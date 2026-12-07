namespace Booking.Infrastructure.Caching;

/// <summary>
/// ADR 0013 / deployment view 5.3: after <see cref="FailureThreshold"/> consecutive Redis failures, Redis is skipped
/// for <see cref="OpenFor"/>; the next call after that tries again, and one more failure opens it again.
/// </summary>
public sealed class RedisCircuit(TimeProvider time)
{
    public const int FailureThreshold = 5;

    public static readonly TimeSpan OpenFor = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private int _failures;
    private DateTimeOffset _openUntil = DateTimeOffset.MinValue;

    public bool IsOpen
    {
        get
        {
            lock (_gate)
            {
                return time.GetUtcNow() < _openUntil;
            }
        }
    }

    public void Success()
    {
        lock (_gate)
        {
            _failures = 0;
        }
    }

    /// <returns>True when this failure opened the circuit.</returns>
    public bool Failure()
    {
        lock (_gate)
        {
            _failures++;
            if (_failures < FailureThreshold)
            {
                return false;
            }

            // Half-open after the pause: one more failure keeps it open.
            _failures = FailureThreshold - 1;
            _openUntil = time.GetUtcNow() + OpenFor;
            return true;
        }
    }
}
