using Loyalty.Api.Application;
using Loyalty.Api.Domain;

namespace Loyalty.UnitTests;

/// <summary>The store and reader over lists: a unit of work commits on <see cref="SaveAsync"/>, as the EF store does.</summary>
internal sealed class InMemoryLoyaltyStore : ILoyaltyStore, ILoyaltyReader
{
    private readonly List<Member> _pendingMembers = [];
    private readonly List<BookingAccrual> _pendingAccruals = [];
    private readonly List<LedgerEntry> _pendingEntries = [];
    private readonly List<(TierChange Change, Guid? CausationId)> _pendingPublished = [];

    public List<Member> Members { get; } = [];

    public List<BookingAccrual> Accruals { get; } = [];

    public List<LedgerEntry> Ledger { get; } = [];

    public List<(TierChange Change, Guid? CausationId)> Published { get; } = [];

    public int Saves { get; private set; }

    public IReadOnlyList<TierRule> Rules { get; private set; } = [];

    public Task LoadRulesAsync(CancellationToken cancellationToken)
    {
        Rules = Tiers.Defaults;
        return Task.CompletedTask;
    }

    public Task<Member?> FindMemberAsync(Guid guestId, CancellationToken cancellationToken) =>
        Task.FromResult(Members.Concat(_pendingMembers).FirstOrDefault(m => m.GuestId == guestId));

    public void AddMember(Member member) => _pendingMembers.Add(member);

    public Task<BookingAccrual?> FindAccrualAsync(Guid bookingId, CancellationToken cancellationToken) =>
        Task.FromResult(Accruals.Concat(_pendingAccruals).FirstOrDefault(a => a.BookingId == bookingId));

    public void AddAccrual(BookingAccrual accrual) => _pendingAccruals.Add(accrual);

    public void AddEntry(LedgerEntry entry)
    {
        if (Ledger.Concat(_pendingEntries).Any(e => e.SourceEventId == entry.SourceEventId))
        {
            throw new InvalidOperationException("Unique SourceEventId violated.");
        }

        _pendingEntries.Add(entry);
    }

    public Task<IReadOnlyList<BookingAccrual>> ListAccrualsAsync(Guid guestId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BookingAccrual>>([.. Accruals.Concat(_pendingAccruals).Where(a => a.GuestId == guestId)]);

    public Task<int> SumManualPointsAsync(Guid guestId, CancellationToken cancellationToken) =>
        Task.FromResult(Ledger.Concat(_pendingEntries).Where(e => e.GuestId == guestId && e.Kind == LedgerKinds.Manual).Sum(e => e.Points));

    public void Publish(TierChange change, Guid? causationId) => _pendingPublished.Add((change, causationId));

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        Members.AddRange(_pendingMembers);
        Accruals.AddRange(_pendingAccruals);
        Ledger.AddRange(_pendingEntries);
        Published.AddRange(_pendingPublished);
        _pendingMembers.Clear();
        _pendingAccruals.Clear();
        _pendingEntries.Clear();
        _pendingPublished.Clear();
        Saves++;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Guid>> ListMembersToPostAsync(DateOnly today, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>([.. Members.Where(m => m.NextPostingOn <= today).Take(limit).Select(m => m.GuestId)]);

    public Task<IReadOnlyList<TierRule>> ListRulesAsync(CancellationToken cancellationToken) => Task.FromResult(Tiers.Defaults);

    public Task<(IReadOnlyList<LedgerLine> Lines, int Total)> ListLedgerAsync(Guid guestId, int skip, int take, CancellationToken cancellationToken)
    {
        var entries = Ledger.Where(e => e.GuestId == guestId).Reverse().ToList();
        IReadOnlyList<LedgerLine> lines =
        [
            .. entries.Skip(skip).Take(take).Select(e =>
            {
                var accrual = Accruals.FirstOrDefault(a => a.BookingId == e.BookingId);
                return new LedgerLine(e, accrual?.CheckOut, accrual?.Cancelled ?? false);
            }),
        ];
        return Task.FromResult((lines, entries.Count));
    }
}

/// <summary>A clock the test moves.</summary>
internal sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
