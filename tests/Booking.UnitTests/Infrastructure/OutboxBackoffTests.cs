using Booking.Infrastructure.Messaging;

namespace Booking.UnitTests.Infrastructure;

/// <summary>F-52 (ADR 0006): 1 s, 2 s, 4 s ... capped at 30 s, plus up to 20 % jitter that never passes the cap.</summary>
public class OutboxBackoffTests
{
    private static readonly OutboxOptions Settings = new();

    [Theory]
    [InlineData(1, 1.0)]
    [InlineData(2, 2.0)]
    [InlineData(3, 4.0)]
    [InlineData(5, 16.0)]
    public void Backoff_doubles_per_attempt(int attempt, double seconds)
    {
        var delay = OutboxRelay.Backoff(attempt, Settings);

        delay.TotalSeconds.ShouldBeInRange(seconds, seconds * 1.2 + 0.001);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(40)]
    [InlineData(int.MaxValue)]
    public void Backoff_never_exceeds_the_cap(int attempt) =>
        OutboxRelay.Backoff(attempt, Settings).ShouldBeLessThanOrEqualTo(Settings.RetryCap);

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void A_row_without_attempts_waits_the_base_delay(int attempt) =>
        OutboxRelay.Backoff(attempt, Settings).ShouldBeGreaterThanOrEqualTo(Settings.RetryBase);
}
