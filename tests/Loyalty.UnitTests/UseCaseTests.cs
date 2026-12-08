using Loyalty.Api.Application;
using Loyalty.Api.Domain;

namespace Loyalty.UnitTests;

public class UseCaseTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    // 2027-03-01 12:00 in Jerusalem (UTC+2): the hotel day is the 1st.
    private readonly ManualTime _time = new(new DateTimeOffset(2027, 3, 1, 10, 0, 0, TimeSpan.Zero));
    private readonly InMemoryLoyaltyStore _store = new();
    private readonly HotelClock _clock;

    public UseCaseTests()
    {
        _clock = new HotelClock(_time, TimeZoneInfo.FindSystemTimeZoneById("Asia/Jerusalem"));
    }

    private AccruePoints Accrue => new(_store, _clock);

    private MemberQueries Queries => new(_store, _clock);

    private static readonly LoyaltyCaller Owner = new(LoyaltyCaller.Guest, Samples.GuestId);
    private static readonly LoyaltyCaller Admin = new(LoyaltyCaller.Admin, null);

    [Fact]
    public async Task A_booking_earns_pending_points_and_one_ledger_entry()
    {
        var change = Samples.Change(6000, version: 1, checkOut: "2027-03-04");

        (await Accrue.HandleAsync(change, Ct)).ShouldBeTrue();

        var entry = _store.Ledger.ShouldHaveSingleItem();
        entry.Kind.ShouldBe(LedgerKinds.Earn);
        entry.Points.ShouldBe(6000);
        entry.SourceEventId.ShouldBe(change.EventId);
        var member = _store.Members.ShouldHaveSingleItem();
        member.PointsBalance.ShouldBe(0);
        member.PendingPoints.ShouldBe(6000);
        member.NextPostingOn.ShouldBe(new DateOnly(2027, 3, 4));
        member.Tier.ShouldBeNull();
        _store.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_redelivered_event_credits_once()
    {
        var change = Samples.Change(6000, version: 1);

        (await Accrue.HandleAsync(change, Ct)).ShouldBeTrue();
        (await Accrue.HandleAsync(change, Ct)).ShouldBeFalse();

        _store.Ledger.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Points_post_on_the_check_out_day_in_the_hotel_zone_and_promote()
    {
        await Accrue.HandleAsync(Samples.Change(6000, version: 1, checkOut: "2027-03-04"), Ct);
        var posting = new PostMaturedPoints(_store, _clock);

        // 2027-03-03 23:30 in Jerusalem: not yet.
        _time.Now = new DateTimeOffset(2027, 3, 3, 21, 30, 0, TimeSpan.Zero);
        (await posting.DueAsync(10, Ct)).ShouldBeEmpty();

        // 2027-03-04 00:30 in Jerusalem, still the 3rd in UTC.
        _time.Now = new DateTimeOffset(2027, 3, 3, 22, 30, 0, TimeSpan.Zero);
        var due = await posting.DueAsync(10, Ct);
        due.ShouldBe([Samples.GuestId]);
        (await posting.PostAsync(Samples.GuestId, Ct)).ShouldBeTrue();
        (await posting.PostAsync(Samples.GuestId, Ct)).ShouldBeFalse();

        var member = _store.Members.ShouldHaveSingleItem();
        member.PointsBalance.ShouldBe(6000);
        member.PendingPoints.ShouldBe(0);
        member.NextPostingOn.ShouldBeNull();
        member.Tier.ShouldBe(Tiers.Silver);
        var (change, causation) = _store.Published.ShouldHaveSingleItem();
        change.ShouldBe(new TierChange(Samples.GuestId, null, Tiers.Silver, 6000, 1, _time.Now));
        causation.ShouldBeNull();
    }

    [Fact]
    public async Task A_cancellation_after_the_stay_reverses_the_points_and_demotes()
    {
        _time.Now = new DateTimeOffset(2027, 3, 10, 10, 0, 0, TimeSpan.Zero);
        await Accrue.HandleAsync(Samples.Change(12_000, version: 1, checkOut: "2027-03-04"), Ct);
        var cancel = Samples.Change(0, version: 2, cancelled: true, kind: LedgerKinds.Reverse);

        await Accrue.HandleAsync(cancel, Ct);

        _store.Ledger.Select(e => (e.Kind, e.Points)).ShouldBe([(LedgerKinds.Earn, 12_000), (LedgerKinds.Reverse, -12_000)]);
        _store.Members.ShouldHaveSingleItem().PointsBalance.ShouldBe(0);
        _store.Published.Select(p => (p.Change.PreviousTier, p.Change.Tier)).ShouldBe([(null, Tiers.Gold), (Tiers.Gold, null)]);
        _store.Published[1].CausationId.ShouldBe(cancel.EventId);
    }

    [Fact]
    public async Task A_change_of_dates_writes_the_difference_only()
    {
        await Accrue.HandleAsync(Samples.Change(4500, version: 1), Ct);
        await Accrue.HandleAsync(Samples.Change(4500, version: 2, kind: LedgerKinds.Adjust), Ct);
        await Accrue.HandleAsync(Samples.Change(6000, version: 3, kind: LedgerKinds.Adjust), Ct);

        _store.Ledger.Select(e => (e.Kind, e.Points)).ShouldBe([(LedgerKinds.Earn, 4500), (LedgerKinds.Adjust, 1500)]);
        _store.Members.ShouldHaveSingleItem().PendingPoints.ShouldBe(6000);
    }

    [Fact]
    public async Task An_erased_member_answers_404_and_earns_nothing_more()
    {
        await Accrue.HandleAsync(Samples.Change(4500, version: 1), Ct);

        (await new EraseMember(_store, _clock).HandleAsync(Samples.GuestId, Samples.At, Ct)).ShouldBeTrue();
        (await new EraseMember(_store, _clock).HandleAsync(Samples.GuestId, Samples.At, Ct)).ShouldBeFalse();
        (await Accrue.HandleAsync(Samples.Change(9000, version: 2, kind: LedgerKinds.Adjust), Ct)).ShouldBeFalse();

        _store.Ledger.ShouldHaveSingleItem();
        await Should.ThrowAsync<MemberNotFoundException>(() => Queries.MemberAsync(Owner, Samples.GuestId, Ct));
        await Should.ThrowAsync<MemberNotFoundException>(() => Queries.LedgerAsync(Owner, Samples.GuestId, 1, 20, Ct));
    }

    [Fact]
    public async Task An_erasure_before_any_booking_blocks_later_events()
    {
        await new EraseMember(_store, _clock).HandleAsync(Samples.GuestId, Samples.At, Ct);

        (await Accrue.HandleAsync(Samples.Change(4500, version: 1), Ct)).ShouldBeFalse();

        _store.Ledger.ShouldBeEmpty();
        _store.Members.ShouldHaveSingleItem().Erased.ShouldBeTrue();
    }

    [Fact]
    public async Task A_guest_who_never_earned_reads_as_an_empty_member()
    {
        var view = await Queries.MemberAsync(Owner, Samples.GuestId, Ct);

        view.Tier.ShouldBeNull();
        view.PointsBalance.ShouldBe(0);
        view.NextTier!.Tier.ShouldBe(Tiers.Silver);
        view.PointsToNextTier.ShouldBe(5000);
        view.UpdatedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Another_guest_is_forbidden()
    {
        var other = new LoyaltyCaller(LoyaltyCaller.Guest, Guid.CreateVersion7());

        await Should.ThrowAsync<LoyaltyForbiddenException>(() => Queries.MemberAsync(other, Samples.GuestId, Ct));
        await Should.ThrowAsync<LoyaltyForbiddenException>(() => Queries.LedgerAsync(other, Samples.GuestId, 1, 20, Ct));
        await Should.ThrowAsync<LoyaltyForbiddenException>(() => Queries.ExportAsync(other, Samples.GuestId, Ct));
        await Should.ThrowAsync<LoyaltyForbiddenException>(
            () => Queries.ExportAsync(new LoyaltyCaller(LoyaltyCaller.Staff, null), Samples.GuestId, Ct));
    }

    [Fact]
    public async Task The_ledger_marks_entries_of_stays_not_ended_as_pending()
    {
        await Accrue.HandleAsync(Samples.Change(4500, version: 1, checkOut: "2027-03-04"), Ct);
        await Accrue.HandleAsync(Samples.Change(1000, version: 1, checkOut: "2027-02-20", bookingId: Guid.CreateVersion7()), Ct);

        var page = await Queries.LedgerAsync(Owner, Samples.GuestId, 1, 20, Ct);

        page.Total.ShouldBe(2);
        page.Items.Select(i => (i.Points, i.Pending)).ShouldBe([(1000, false), (4500, true)]);
        page.Items[1].StayCheckOut.ShouldBe(new DateOnly(2027, 3, 4));
    }

    [Fact]
    public async Task An_admin_credits_with_a_reason_and_a_role_and_the_tier_follows()
    {
        var view = await new AdjustPoints(_store, _clock).HandleAsync(Admin, Samples.GuestId, 10_000, AdjustmentReasons.Goodwill, Queries, Ct);

        view.Tier!.Tier.ShouldBe(Tiers.Gold);
        view.PointsBalance.ShouldBe(10_000);
        var entry = _store.Ledger.ShouldHaveSingleItem();
        entry.Kind.ShouldBe(LedgerKinds.Manual);
        entry.ReasonCode.ShouldBe(AdjustmentReasons.Goodwill);
        entry.ActorRole.ShouldBe(LoyaltyCaller.Admin);
        entry.BookingId.ShouldBeNull();
        _store.Published.ShouldHaveSingleItem().Change.Tier.ShouldBe(Tiers.Gold);
    }

    [Fact]
    public async Task A_debit_below_zero_is_refused_and_writes_nothing()
    {
        var adjust = new AdjustPoints(_store, _clock);
        await adjust.HandleAsync(Admin, Samples.GuestId, 100, AdjustmentReasons.Goodwill, Queries, Ct);

        await Should.ThrowAsync<InsufficientPointsException>(
            () => adjust.HandleAsync(Admin, Samples.GuestId, -101, AdjustmentReasons.Correction, Queries, Ct));
        await adjust.HandleAsync(Admin, Samples.GuestId, -100, AdjustmentReasons.Correction, Queries, Ct);

        _store.Ledger.Sum(e => e.Points).ShouldBe(0);
        _store.Ledger.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Only_admins_adjust()
    {
        await Should.ThrowAsync<LoyaltyForbiddenException>(() =>
            new AdjustPoints(_store, _clock).HandleAsync(new LoyaltyCaller(LoyaltyCaller.Staff, null), Samples.GuestId, 10, AdjustmentReasons.Goodwill,
                Queries, Ct));

        _store.Ledger.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_export_holds_the_member_and_the_whole_ledger()
    {
        await Accrue.HandleAsync(Samples.Change(4500, version: 1), Ct);

        var export = await Queries.ExportAsync(Owner, Samples.GuestId, Ct);

        export.Member.PendingPoints.ShouldBe(4500);
        export.Ledger.ShouldHaveSingleItem().Kind.ShouldBe(LedgerKinds.Earn);
        export.ExportedAt.ShouldBe(_time.Now);
    }
}
