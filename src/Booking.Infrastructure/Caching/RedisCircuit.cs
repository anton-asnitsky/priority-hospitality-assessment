namespace Booking.Infrastructure.Caching;

/// <summary>
/// ADR 0013 / deployment view 5.2: after <see cref="FailureThreshold"/> consecutive Redis failures, Redis is skipped
/// for <see cref="OpenFor"/>. Then one call at a time probes it (half-open): a success closes the circuit, a failure
/// opens it again, and every other call keeps skipping Redis meanwhile.
/// </summary>
public sealed class RedisCircuit(TimeProvider time)
{
    public const int FailureThreshold = 5;

    public static readonly TimeSpan OpenFor = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private int _failures;
    private bool _tripped;
    private bool _probing;
    private DateTimeOffset _openUntil = DateTimeOffset.MinValue;

    /// <summary>True while Redis is skipped (open, or half-open with a probe already in flight).</summary>
    public bool IsOpen
    {
        get
        {
            lock (_gate)
            {
                return time.GetUtcNow() < _openUntil || (_tripped && _probing);
            }
        }
    }

    /// <summary>Whether this call may use Redis; in the half-open state only the first caller may (the probe).</summary>
    public bool TryEnter()
    {
        lock (_gate)
        {
            if (time.GetUtcNow() < _openUntil)
            {
                return false;
            }

            if (!_tripped)
            {
                return true;
            }

            if (_probing)
            {
                return false;
            }

            _probing = true;
            return true;
        }
    }

    /// <summary>The probe ended without an answer (cancelled): the next caller may probe instead.</summary>
    public void Abandon()
    {
        lock (_gate)
        {
            _probing = false;
        }
    }

    public void Success()
    {
        lock (_gate)
        {
            _failures = 0;
            _tripped = false;
            _probing = false;
        }
    }

    /// <returns>True when this failure opened the circuit.</returns>
    public bool Failure()
    {
        lock (_gate)
        {
            _probing = false;
            _failures++;
            if (!_tripped && _failures < FailureThreshold)
            {
                return false;
            }

            _tripped = true;
            _openUntil = time.GetUtcNow() + OpenFor;
            return true;
        }
    }
}
