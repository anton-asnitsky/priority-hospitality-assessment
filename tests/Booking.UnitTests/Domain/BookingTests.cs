using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.UnitTests.Domain;

public class BookingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid GuestId = Guid.CreateVersion7();
    private static readonly StayPeriod Stay = StayPeriod.Create(new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 13)).Value;

    [Fact]
    public void New_booking_is_confirmed_with_a_uuid_v7_id()
    {
        var booking = BookingEntity.Create(GuestId, roomId: 6, Stay, 300m, Now);

        booking.Id.Version.ShouldBe(7);
        booking.Status.ShouldBe(BookingStatus.Confirmed);
        booking.GuestId.ShouldBe(GuestId);
        booking.RoomId.ShouldBe(6);
        booking.CheckIn.ShouldBe(Stay.CheckIn);
        booking.CheckOut.ShouldBe(Stay.CheckOut);
        booking.Stay.ShouldBe(Stay);
        booking.TotalAmount.ShouldBe(300m);
        booking.HotelId.ShouldBe(Room.DefaultHotelId);
        booking.CreatedAt.ShouldBe(Now);
        booking.UpdatedAt.ShouldBe(Now);
    }

    [Fact]
    public void Total_is_rounded_to_cents()
    {
        BookingEntity.Create(GuestId, 6, Stay, 100.005m, Now).TotalAmount.ShouldBe(100.00m);
    }

    [Fact]
    public void Timestamps_must_be_utc()
    {
        Should.Throw<ArgumentException>(() => BookingEntity.Create(GuestId, 6, Stay, 300m, Now.ToOffset(TimeSpan.FromHours(2))));
    }

    [Fact]
    public void Invalid_arguments_are_rejected()
    {
        Should.Throw<ArgumentException>(() => BookingEntity.Create(Guid.Empty, 6, Stay, 300m, Now));
        Should.Throw<ArgumentOutOfRangeException>(() => BookingEntity.Create(GuestId, 0, Stay, 300m, Now));
        Should.Throw<ArgumentOutOfRangeException>(() => BookingEntity.Create(GuestId, 6, Stay, -1m, Now));
        Should.Throw<ArgumentNullException>(() => BookingEntity.Create(GuestId, 6, null!, 300m, Now));
    }

    [Fact]
    public void Create_raises_booking_created()
    {
        var booking = BookingEntity.Create(GuestId, 6, Stay, 300m, Now);

        var created = booking.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<BookingCreated>();
        created.ShouldBe(new BookingCreated(booking.Id, GuestId, 6, Stay.CheckIn, Stay.CheckOut, 300m, Now));

        booking.ClearDomainEvents();
        booking.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Change_updates_the_stay_and_raises_booking_updated()
    {
        var booking = BookingEntity.Create(GuestId, 6, Stay, 300m, Now);
        booking.ClearDomainEvents();
        var later = Now.AddDays(1);
        var newStay = StayPeriod.Create(new DateOnly(2027, 1, 11), new DateOnly(2027, 1, 15)).Value;

        booking.Change(7, newStay, 400.004m, PriceSource.PricingService, new DateOnly(2026, 12, 8), later).IsSuccess.ShouldBeTrue();

        booking.RoomId.ShouldBe(7);
        booking.Stay.ShouldBe(newStay);
        booking.TotalAmount.ShouldBe(400m);
        booking.PriceSource.ShouldBe(PriceSource.PricingService);
        booking.UpdatedAt.ShouldBe(later);
        booking.CreatedAt.ShouldBe(Now);
        booking.DomainEvents.ShouldHaveSingleItem().ShouldBe(new BookingUpdated(
            booking.Id, GuestId, new BookingStay(6, Stay.CheckIn, Stay.CheckOut, 300m), new BookingStay(7, newStay.CheckIn, newStay.CheckOut, 400m, PriceSource: PriceSource.PricingService), later));
    }

    [Fact]
    public void Unchanged_stay_records_nothing()
    {
        var booking = BookingEntity.Create(GuestId, 6, Stay, 300m, Now);
        booking.ClearDomainEvents();

        booking.Change(6, Stay, 300m, PriceSource.Fallback, new DateOnly(2026, 12, 8), Now.AddDays(1)).IsSuccess.ShouldBeTrue();

        booking.DomainEvents.ShouldBeEmpty();
        booking.UpdatedAt.ShouldBe(Now);
        // The charged total did not change, so neither did where it came from.
        booking.PriceSource.ShouldBe(PriceSource.Static);
    }

    [Theory]
    [InlineData(2027, 1, 8, true)]
    [InlineData(2027, 1, 9, true)]
    [InlineData(2027, 1, 10, false)]
    [InlineData(2027, 1, 11, false)]
    public void Stay_can_be_changed_until_the_day_before_check_in(int year, int month, int day, bool modifiable)
    {
        var booking = BookingEntity.Create(GuestId, 6, Stay, 300m, Now);
        var today = new DateOnly(year, month, day);

        booking.IsModifiable(today).ShouldBe(modifiable);
        var result = booking.Change(6, StayPeriod.Create(Stay.CheckIn, Stay.CheckOut.AddDays(1)).Value, 400m, PriceSource.Static, today, Now);
        result.IsSuccess.ShouldBe(modifiable);
        if (!modifiable)
        {
            result.Error.ShouldBe(BookingDomainErrors.NotModifiable);
            booking.TotalAmount.ShouldBe(300m);
        }
    }

    [Fact]
    public void Cancel_sets_cancelled_and_raises_booking_cancelled_once()
    {
        var booking = BookingEntity.Create(GuestId, 6, Stay, 300m, Now);
        booking.ClearDomainEvents();
        var later = Now.AddDays(1);

        var first = booking.Cancel(new DateOnly(2026, 12, 8), later);
        var again = booking.Cancel(new DateOnly(2026, 12, 9), later.AddDays(1));

        first.Value.ShouldBeTrue();
        again.Value.ShouldBeFalse();
        booking.Status.ShouldBe(BookingStatus.Cancelled);
        booking.UpdatedAt.ShouldBe(later);
        booking.DomainEvents.ShouldHaveSingleItem().ShouldBe(new BookingCancelled(booking.Id, GuestId, 6, Stay.CheckIn, Stay.CheckOut, later));
    }

    [Theory]
    [InlineData(2027, 1, 9, true)]
    [InlineData(2027, 1, 10, false)]
    [InlineData(2027, 1, 11, false)]
    public void Cancel_is_allowed_until_the_day_before_check_in(int year, int month, int day, bool allowed)
    {
        var booking = BookingEntity.Create(GuestId, 6, Stay, 300m, Now);

        var result = booking.Cancel(new DateOnly(year, month, day), Now);

        result.IsSuccess.ShouldBe(allowed);
        booking.Status.ShouldBe(allowed ? BookingStatus.Cancelled : BookingStatus.Confirmed);
        if (!allowed)
        {
            result.Error.ShouldBe(BookingDomainErrors.NotCancellable);
        }
    }

    [Fact]
    public void Cancelled_booking_cannot_be_changed()
    {
        var booking = BookingEntity.Create(GuestId, 6, Stay, 300m, Now);
        booking.Cancel(new DateOnly(2026, 12, 8), Now);

        booking.Change(6, Stay, 300m, PriceSource.Static, new DateOnly(2026, 12, 8), Now).Error.ShouldBe(BookingDomainErrors.NotModifiable);
    }
}
