using Loyalty.Api.Domain;

namespace Loyalty.UnitTests;

public class BookingAccrualTests
{
    private static BookingAccrual NewAccrual() => new(Samples.BookingId, Samples.GuestId);

    [Fact]
    public void The_first_event_credits_the_booking_points()
    {
        var accrual = NewAccrual();

        accrual.Apply(Samples.Change(4500, version: 1), Samples.At).ShouldBe(4500);

        accrual.Points.ShouldBe(4500);
        accrual.StreamVersion.ShouldBe(1);
        accrual.CheckOut.ShouldBe(new DateOnly(2027, 3, 4));
    }

    [Fact]
    public void A_change_of_dates_moves_the_points_by_the_difference()
    {
        var accrual = NewAccrual();
        accrual.Apply(Samples.Change(4500, version: 1), Samples.At);

        accrual.Apply(Samples.Change(6000, version: 2, checkOut: "2027-03-05", kind: LedgerKinds.Adjust), Samples.At).ShouldBe(1500);
        accrual.Apply(Samples.Change(3000, version: 3, kind: LedgerKinds.Adjust), Samples.At).ShouldBe(-3000);

        accrual.Points.ShouldBe(3000);
        accrual.CheckOut.ShouldBe(new DateOnly(2027, 3, 4));
    }

    [Fact]
    public void A_cancellation_takes_every_point_back()
    {
        var accrual = NewAccrual();
        accrual.Apply(Samples.Change(4500, version: 1), Samples.At);

        accrual.Apply(Samples.Change(0, version: 2, cancelled: true, kind: LedgerKinds.Reverse), Samples.At).ShouldBe(-4500);

        accrual.Points.ShouldBe(0);
        accrual.Cancelled.ShouldBeTrue();
    }

    [Fact]
    public void A_duplicate_or_older_event_changes_nothing()
    {
        var accrual = NewAccrual();
        accrual.Apply(Samples.Change(4500, version: 2, kind: LedgerKinds.Adjust), Samples.At);

        accrual.Apply(Samples.Change(4500, version: 2, kind: LedgerKinds.Adjust), Samples.At).ShouldBeNull();
        accrual.Apply(Samples.Change(9999, version: 1), Samples.At).ShouldBeNull();

        accrual.Points.ShouldBe(4500);
        accrual.StreamVersion.ShouldBe(2);
    }

    [Fact]
    public void A_cancellation_that_overtakes_the_creation_leaves_no_points()
    {
        var accrual = NewAccrual();

        accrual.Apply(Samples.Change(0, version: 2, cancelled: true, kind: LedgerKinds.Reverse), Samples.At).ShouldBe(0);
        accrual.Apply(Samples.Change(4500, version: 1), Samples.At).ShouldBeNull();

        accrual.Points.ShouldBe(0);
    }

    [Fact]
    public void A_cancelled_booking_never_earns_again()
    {
        var accrual = NewAccrual();
        accrual.Apply(Samples.Change(0, version: 2, cancelled: true, kind: LedgerKinds.Reverse), Samples.At);

        accrual.Apply(Samples.Change(4500, version: 3, kind: LedgerKinds.Adjust), Samples.At).ShouldBe(0);

        accrual.Points.ShouldBe(0);
    }

    [Fact]
    public void An_event_of_another_booking_or_guest_is_refused()
    {
        var accrual = NewAccrual();

        Should.Throw<ArgumentException>(() => accrual.Apply(Samples.Change(10, version: 1, bookingId: Guid.CreateVersion7()), Samples.At));
    }
}
