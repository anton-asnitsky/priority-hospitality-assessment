using Loyalty.Api.Domain;

namespace Loyalty.Api.Application;

/// <summary>The signed-in caller: one role and, for a Guest, the guest id from the token's <c>guest_id</c> claim.</summary>
public sealed record LoyaltyCaller(string Role, Guid? GuestId)
{
    public const string Guest = "Guest";
    public const string Staff = "Staff";
    public const string Admin = "Admin";
}

/// <summary>
/// ADR 0014 section 3, row "Loyalty (F-71)": a Guest reads their own membership, Staff read any member, an Admin reads
/// and adjusts. The export is the guest's own or an Admin's, like the booking export (F-62). Another guest's member is
/// 403, not 404 (D-04).
/// </summary>
public static class LoyaltyAccess
{
    public static bool CanRead(LoyaltyCaller caller, Guid guestId)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.Role switch
        {
            LoyaltyCaller.Admin or LoyaltyCaller.Staff => true,
            LoyaltyCaller.Guest => caller.GuestId == guestId,
            _ => false,
        };
    }

    public static bool CanExport(LoyaltyCaller caller, Guid guestId)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.Role == LoyaltyCaller.Admin || (caller.Role == LoyaltyCaller.Guest && caller.GuestId == guestId);
    }

    public static bool CanAdjust(LoyaltyCaller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.Role == LoyaltyCaller.Admin;
    }
}

/// <summary>403.</summary>
public sealed class LoyaltyForbiddenException() : Exception("The caller may not access this member.");

/// <summary>404: the member was erased (F-62).</summary>
public sealed class MemberNotFoundException() : Exception("No such member.");

/// <summary>409: a debit would take the balance below zero.</summary>
public sealed class InsufficientPointsException() : Exception("The balance does not cover the debit.");

/// <summary>A member as the API shows it; a guest who never earned anything is a member with zero points.</summary>
public sealed record MemberView(
    Guid GuestId,
    TierRule? Tier,
    int PointsBalance,
    int PendingPoints,
    TierRule? NextTier,
    int? PointsToNextTier,
    DateTimeOffset? UpdatedAt);

/// <summary>One ledger line as the API shows it; <see cref="Pending"/> while the booking's stay has not ended.</summary>
public sealed record LedgerItem(
    long Id,
    string Kind,
    int Points,
    Guid? BookingId,
    DateOnly? StayCheckOut,
    bool Pending,
    string? ReasonCode,
    string? ActorRole,
    DateTimeOffset OccurredAt);

public sealed record LedgerPage(IReadOnlyList<LedgerItem> Items, int Page, int PageSize, int Total);

public sealed record MemberExport(MemberView Member, IReadOnlyList<LedgerItem> Ledger, DateTimeOffset ExportedAt);

/// <summary>Read use cases: tiers, member, ledger page and the GDPR export (F-62 joins loyalty, ADR 0015).</summary>
public sealed class MemberQueries(ILoyaltyReader reader, HotelClock clock)
{
    /// <summary>The export holds at most this many entries; a member's ledger is a few rows per stay.</summary>
    public const int MaxExportEntries = 10_000;

    public Task<IReadOnlyList<TierRule>> TiersAsync(CancellationToken cancellationToken) => reader.ListRulesAsync(cancellationToken);

    public async Task<MemberView> MemberAsync(LoyaltyCaller caller, Guid guestId, CancellationToken cancellationToken)
    {
        if (!LoyaltyAccess.CanRead(caller, guestId))
        {
            throw new LoyaltyForbiddenException();
        }

        return await ViewAsync(guestId, cancellationToken);
    }

    public async Task<LedgerPage> LedgerAsync(LoyaltyCaller caller, Guid guestId, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (!LoyaltyAccess.CanRead(caller, guestId))
        {
            throw new LoyaltyForbiddenException();
        }

        await EnsureNotErasedAsync(guestId, cancellationToken);
        var (lines, total) = await reader.ListLedgerAsync(guestId, (page - 1) * pageSize, pageSize, cancellationToken);
        return new LedgerPage([.. lines.Select(Item)], page, pageSize, total);
    }

    public async Task<MemberExport> ExportAsync(LoyaltyCaller caller, Guid guestId, CancellationToken cancellationToken)
    {
        if (!LoyaltyAccess.CanExport(caller, guestId))
        {
            throw new LoyaltyForbiddenException();
        }

        var member = await ViewAsync(guestId, cancellationToken);
        var (lines, _) = await reader.ListLedgerAsync(guestId, 0, MaxExportEntries, cancellationToken);
        return new MemberExport(member, [.. lines.Select(Item)], clock.Now);
    }

    private async Task<MemberView> ViewAsync(Guid guestId, CancellationToken cancellationToken)
    {
        var rules = await reader.ListRulesAsync(cancellationToken);
        var member = await reader.FindMemberAsync(guestId, cancellationToken);
        if (member is { Erased: true })
        {
            throw new MemberNotFoundException();
        }

        var balance = Math.Max(0, member?.PointsBalance ?? 0);
        var tier = rules.FirstOrDefault(r => r.Tier == member?.Tier);
        var next = Tiers.Next(tier, rules);
        return new MemberView(guestId, tier, balance, member?.PendingPoints ?? 0, next, next is null ? null : Math.Max(0, next.MinPoints - balance),
            member?.UpdatedAt);
    }

    private async Task EnsureNotErasedAsync(Guid guestId, CancellationToken cancellationToken)
    {
        if (await reader.FindMemberAsync(guestId, cancellationToken) is { Erased: true })
        {
            throw new MemberNotFoundException();
        }
    }

    private LedgerItem Item(LedgerLine line)
    {
        var entry = line.Entry;
        var pending = entry.Kind != LedgerKinds.Manual && !line.BookingCancelled && line.StayCheckOut is { } end && end > clock.Today;
        return new LedgerItem(entry.Id, entry.Kind, entry.Points, entry.BookingId, line.StayCheckOut, pending, entry.ReasonCode, entry.ActorRole,
            entry.OccurredAt);
    }
}

/// <summary>
/// Admin's manual credit or debit (ADR 0014: Admin "read + adjust"). The reason is a code, the actor recorded as a role;
/// the request is audited by the security log line of the endpoint. A debit may not take the balance below zero.
/// </summary>
public sealed class AdjustPoints(ILoyaltyStore store, HotelClock clock)
{
    public const int MaxPoints = 1_000_000;

    public async Task<MemberView> HandleAsync(LoyaltyCaller caller, Guid guestId, int points, string reasonCode, MemberQueries queries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(queries);
        if (!LoyaltyAccess.CanAdjust(caller))
        {
            throw new LoyaltyForbiddenException();
        }

        await store.LoadRulesAsync(cancellationToken);
        var now = clock.Now;
        var member = await store.FindMemberAsync(guestId, cancellationToken);
        if (member is { Erased: true })
        {
            throw new MemberNotFoundException();
        }

        if (member is null)
        {
            member = new Member(guestId, now);
            store.AddMember(member);
        }

        if (points < 0 && member.PointsBalance + points < 0)
        {
            throw new InsufficientPointsException();
        }

        var eventId = Guid.CreateVersion7(now);
        store.AddEntry(new LedgerEntry(guestId, eventId, LedgerKinds.Manual, points, bookingId: null, now, now, reasonCode, caller.Role));
        await MemberBalances.RefreshAsync(store, member, clock, causationId: null, cancellationToken);
        await store.SaveAsync(cancellationToken);
        return await queries.MemberAsync(caller, guestId, cancellationToken);
    }
}
