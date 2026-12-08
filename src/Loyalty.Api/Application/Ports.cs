using Loyalty.Api.Domain;

namespace Loyalty.Api.Application;

/// <summary>
/// One unit of work on a member: the rows below are loaded and tracked, and <see cref="SaveAsync"/> commits them with the
/// outbox rows in one transaction (ADR 0006), so a tier change is published exactly when it committed.
/// </summary>
public interface ILoyaltyStore
{
    IReadOnlyList<TierRule> Rules { get; }

    Task LoadRulesAsync(CancellationToken cancellationToken);

    Task<Member?> FindMemberAsync(Guid guestId, CancellationToken cancellationToken);

    void AddMember(Member member);

    Task<BookingAccrual?> FindAccrualAsync(Guid bookingId, CancellationToken cancellationToken);

    void AddAccrual(BookingAccrual accrual);

    void AddEntry(LedgerEntry entry);

    /// <summary>The guest's bookings, including any added or changed in this unit of work.</summary>
    Task<IReadOnlyList<BookingAccrual>> ListAccrualsAsync(Guid guestId, CancellationToken cancellationToken);

    /// <summary>Sum of the guest's manual entries, including any added in this unit of work.</summary>
    Task<int> SumManualPointsAsync(Guid guestId, CancellationToken cancellationToken);

    void Publish(TierChange change, Guid? causationId);

    /// <summary>Commits; a concurrent write to the same member or booking surfaces as <see cref="ConcurrentUpdateException"/>.</summary>
    Task SaveAsync(CancellationToken cancellationToken);

    /// <summary>Members whose next pending stay ends on or before <paramref name="today"/>.</summary>
    Task<IReadOnlyList<Guid>> ListMembersToPostAsync(DateOnly today, int limit, CancellationToken cancellationToken);
}

/// <summary>Read side of the API.</summary>
public interface ILoyaltyReader
{
    Task<IReadOnlyList<TierRule>> ListRulesAsync(CancellationToken cancellationToken);

    Task<Member?> FindMemberAsync(Guid guestId, CancellationToken cancellationToken);

    /// <summary>One page of the ledger, newest first, with the stay end of each booking entry.</summary>
    Task<(IReadOnlyList<LedgerLine> Lines, int Total)> ListLedgerAsync(Guid guestId, int skip, int take, CancellationToken cancellationToken);
}

/// <summary>A ledger entry with the current state of its booking.</summary>
public sealed record LedgerLine(LedgerEntry Entry, DateOnly? StayCheckOut, bool BookingCancelled);

/// <summary>Another event or request changed the same member or booking first; the caller retries.</summary>
public sealed class ConcurrentUpdateException(string message, Exception inner) : Exception(message, inner);

/// <summary><c>Loyalty:*</c>.</summary>
public sealed class LoyaltyOptions
{
    public const string SectionName = "Loyalty";

    /// <summary>IANA id of the hotel's zone: points post on the check-out day in that zone (D-09).</summary>
    public string TimeZone { get; set; } = "Asia/Jerusalem";

    /// <summary>How often the posting job looks for ended stays.</summary>
    public TimeSpan PostingInterval { get; set; } = TimeSpan.FromMinutes(5);

    public int PostingBatchSize { get; set; } = 100;
}

/// <summary>"Today" in the hotel's zone (D-09).</summary>
public sealed class HotelClock(TimeProvider time, TimeZoneInfo zone)
{
    public DateTimeOffset Now => time.GetUtcNow();

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);
}
