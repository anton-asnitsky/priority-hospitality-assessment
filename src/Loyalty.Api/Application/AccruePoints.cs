using Loyalty.Api.Domain;

namespace Loyalty.Api.Application;

/// <summary>
/// Booking events into the ledger (services.md 6.5): <c>BookingCreated</c> earns, <c>BookingDatesChanged</c> adjusts by
/// the delta of the new total, <c>BookingCancelled</c> reverses. Idempotent: a duplicate or stale event (stream version
/// not newer than the booking's) changes nothing, and <c>SourceEventId</c> is unique in the ledger. After each write the
/// member's balances and tier are recomputed in the same transaction; a tier change goes to the outbox.
/// </summary>
public sealed class AccruePoints(ILoyaltyStore store, HotelClock clock)
{
    /// <returns>False when the event changed nothing (duplicate, stale or erased member).</returns>
    public async Task<bool> HandleAsync(BookingPointsChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        await store.LoadRulesAsync(cancellationToken);
        var now = clock.Now;
        var member = await store.FindMemberAsync(change.GuestId, cancellationToken);
        if (member is { Erased: true })
        {
            return false;
        }

        var accrual = await store.FindAccrualAsync(change.BookingId, cancellationToken);
        if (accrual is null)
        {
            accrual = new BookingAccrual(change.BookingId, change.GuestId);
            store.AddAccrual(accrual);
        }

        var delta = accrual.Apply(change, now);
        if (delta is null)
        {
            return false;
        }

        if (member is null)
        {
            member = new Member(change.GuestId, now);
            store.AddMember(member);
        }

        if (delta != 0)
        {
            store.AddEntry(new LedgerEntry(change.GuestId, change.EventId, change.Kind, delta.Value, change.BookingId, change.OccurredAt, now));
        }

        await MemberBalances.RefreshAsync(store, member, clock, causationId: change.EventId, cancellationToken);
        await store.SaveAsync(cancellationToken);
        return true;
    }
}

/// <summary>Recomputes a member from their bookings and manual entries and queues a tier change.</summary>
internal static class MemberBalances
{
    public static async Task RefreshAsync(ILoyaltyStore store, Member member, HotelClock clock, Guid? causationId, CancellationToken cancellationToken)
    {
        var accruals = await store.ListAccrualsAsync(member.GuestId, cancellationToken);
        var manual = await store.SumManualPointsAsync(member.GuestId, cancellationToken);
        var balances = Balances.Compute(accruals, manual, clock.Today);
        if (member.Update(balances, store.Rules, clock.Now) is { } change)
        {
            store.Publish(change, causationId);
        }
    }
}

/// <summary>
/// The daily side of "pending until the stay ends": recomputes members whose next pending stay has ended, so their
/// points post and their tier follows. Each member is its own transaction; a member a concurrent event changed is
/// skipped and picked up on the next pass (that event already recomputed it).
/// </summary>
public sealed class PostMaturedPoints(ILoyaltyStore store, HotelClock clock)
{
    public Task<IReadOnlyList<Guid>> DueAsync(int limit, CancellationToken cancellationToken) =>
        store.ListMembersToPostAsync(clock.Today, limit, cancellationToken);

    /// <returns>False when nothing was due any more.</returns>
    public async Task<bool> PostAsync(Guid guestId, CancellationToken cancellationToken)
    {
        await store.LoadRulesAsync(cancellationToken);
        var member = await store.FindMemberAsync(guestId, cancellationToken);
        if (member is null || member.Erased || member.NextPostingOn is not { } due || due > clock.Today)
        {
            return false;
        }

        await MemberBalances.RefreshAsync(store, member, clock, causationId: null, cancellationToken);
        await store.SaveAsync(cancellationToken);
        return true;
    }
}

/// <summary>
/// F-62 (ADR 0015 step 4): <c>GuestErased</c> pseudonymises the member. The ledger and its totals stay (ids and amounts
/// only, retained like the bookings); the tier goes, nothing is pending, and later booking events of the guest are
/// ignored. A member row is created when none exists, so a booking event that arrives after the erasure cannot open one.
/// </summary>
public sealed class EraseMember(ILoyaltyStore store, HotelClock clock)
{
    public async Task<bool> HandleAsync(Guid guestId, DateTimeOffset erasedAt, CancellationToken cancellationToken)
    {
        var member = await store.FindMemberAsync(guestId, cancellationToken);
        if (member is null)
        {
            member = new Member(guestId, clock.Now);
            store.AddMember(member);
        }

        if (!member.Erase(erasedAt))
        {
            return false;
        }

        await store.SaveAsync(cancellationToken);
        return true;
    }
}
