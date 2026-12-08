using Microsoft.EntityFrameworkCore;
using Pricing.Api.Application;
using Pricing.Api.Infrastructure.Persistence;

namespace Pricing.IntegrationTests;

/// <summary>
/// F-71 (DBA review): a tier change and the erasure arrive on separate queues, so they can be handled at once. Both
/// <c>StreamVersion</c> and <c>Erased</c> are concurrency tokens; the loser's write fails, is retried, and the retry
/// leaves the tombstone in place. Two first inserts for one guest end in a unique violation, also retried.
/// </summary>
[Collection(PricingTestGroup.Name)]
public sealed class MemberTierConcurrencyTests(PricingFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tier_change_read_before_an_erasure_commits_is_rejected_and_dropped_on_retry()
    {
        var guest = Guid.CreateVersion7();
        await using (var seed = fixture.CreateAppContext())
        {
            (await new MemberTierStore(seed, TimeProvider.System).ApplyAsync(new TierChange(guest, "Silver", 1), Ct)).ShouldBeTrue();
        }

        await using var slow = fixture.CreateAppContext();
        await using var fast = fixture.CreateAppContext();
        (await slow.MemberTiers.SingleAsync(m => m.GuestId == guest, Ct)).StreamVersion.ShouldBe(1);
        (await new MemberTierStore(fast, TimeProvider.System).EraseAsync(guest, Ct)).ShouldBeTrue();

        var slowStore = new MemberTierStore(slow, TimeProvider.System);
        var conflict = await Should.ThrowAsync<InvalidOperationException>(() => slowStore.ApplyAsync(new TierChange(guest, "Gold", 2), Ct));
        conflict.InnerException.ShouldBeOfType<DbUpdateConcurrencyException>();
        (await slowStore.ApplyAsync(new TierChange(guest, "Gold", 2), Ct)).ShouldBeFalse();

        await using var check = fixture.CreateAppContext();
        var row = await check.MemberTiers.AsNoTracking().SingleAsync(m => m.GuestId == guest, Ct);
        (row.Erased, row.Tier, row.StreamVersion).ShouldBe((true, (string?)null, 1));
    }

    [Fact]
    public async Task Two_first_writes_for_one_guest_end_in_a_retry_for_the_second()
    {
        var guest = Guid.CreateVersion7();
        await using var first = fixture.CreateAppContext();
        await using var second = fixture.CreateAppContext();
        // Both found no row; the erasure commits its tombstone first.
        (await second.MemberTiers.AnyAsync(m => m.GuestId == guest, Ct)).ShouldBeFalse();
        (await new MemberTierStore(first, TimeProvider.System).EraseAsync(guest, Ct)).ShouldBeTrue();

        var store = new MemberTierStore(second, TimeProvider.System);
        second.MemberTiers.Add(Pricing.Api.Domain.MemberTier.Create(guest, "Gold", 1, DateTimeOffset.UtcNow));
        var conflict = await Should.ThrowAsync<DbUpdateException>(() => second.SaveChangesAsync(Ct));
        conflict.InnerException.ShouldBeOfType<Npgsql.PostgresException>().SqlState.ShouldBe(Npgsql.PostgresErrorCodes.UniqueViolation);
        second.ChangeTracker.Clear();
        // The retry finds the tombstone.
        (await store.ApplyAsync(new TierChange(guest, "Gold", 1), Ct)).ShouldBeFalse();
    }
}
