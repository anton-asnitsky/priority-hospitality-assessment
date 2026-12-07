using Microsoft.EntityFrameworkCore;
using Pricing.Api.Application;
using Pricing.Api.Infrastructure.Persistence;

namespace Pricing.IntegrationTests;

/// <summary>
/// Events of one booking arrive on separate queues, so two consumers can handle them at the same time. The stream
/// version is a concurrency token: the slower writer's UPDATE matches no row and is retried, never committed over a
/// newer state (DBA/security review of F-53).
/// </summary>
[Collection(PricingTestGroup.Name)]
public sealed class StayStoreConcurrencyTests(PricingFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_older_event_read_before_a_newer_commit_is_rejected_and_dropped_on_retry()
    {
        var id = Guid.CreateVersion7();
        await using (var seed = fixture.CreateAppContext())
        {
            (await new StayStore(seed, TimeProvider.System).ApplyAsync(Change(id, 1, cancelled: false), Ct)).ShouldBeTrue();
        }

        await using var slow = fixture.CreateAppContext();
        await using var fast = fixture.CreateAppContext();
        // The slow consumer has read version 1 (the row stays tracked) before the fast one commits version 3.
        (await slow.BookedStays.SingleAsync(s => s.BookingId == id, Ct)).StreamVersion.ShouldBe(1);
        (await new StayStore(fast, TimeProvider.System).ApplyAsync(Change(id, 3, cancelled: true), Ct)).ShouldBeTrue();

        var slowStore = new StayStore(slow, TimeProvider.System);
        var conflict = await Should.ThrowAsync<InvalidOperationException>(() => slowStore.ApplyAsync(Change(id, 2, cancelled: false), Ct));
        conflict.InnerException.ShouldBeOfType<DbUpdateConcurrencyException>();
        // The consumer's retry re-reads version 3 and drops version 2 as stale.
        (await slowStore.ApplyAsync(Change(id, 2, cancelled: false), Ct)).ShouldBeFalse();

        await AssertStoredAsync(id, version: 3, cancelled: true);
    }

    [Fact]
    public async Task Concurrent_events_of_one_booking_always_end_at_the_newest_version()
    {
        for (var round = 0; round < 20; round++)
        {
            var id = Guid.CreateVersion7();
            await using (var seed = fixture.CreateAppContext())
            {
                await new StayStore(seed, TimeProvider.System).ApplyAsync(Change(id, 1, cancelled: false), Ct);
            }

            await Task.WhenAll(ApplyWithRetryAsync(Change(id, 3, cancelled: true)), ApplyWithRetryAsync(Change(id, 2, cancelled: false)));

            await AssertStoredAsync(id, version: 3, cancelled: true);
        }
    }

    private async Task ApplyWithRetryAsync(StayChange change)
    {
        await Task.Yield();
        await using var db = fixture.CreateAppContext();
        var store = new StayStore(db, TimeProvider.System);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await store.ApplyAsync(change, Ct);
                return;
            }
            catch (InvalidOperationException) when (attempt < 5)
            {
                // Same as the consumer host: a transient failure is retried.
            }
        }
    }

    private async Task AssertStoredAsync(Guid id, int version, bool cancelled)
    {
        await using var db = fixture.CreateAppContext();
        var stay = await db.BookedStays.AsNoTracking().SingleAsync(s => s.BookingId == id, Ct);
        stay.StreamVersion.ShouldBe(version);
        stay.Cancelled.ShouldBe(cancelled);
    }

    private static StayChange Change(Guid id, int version, bool cancelled) =>
        new(id, 1, "Deluxe", new DateOnly(2029, 1, 10), new DateOnly(2029, 1, 12), cancelled, version);
}
