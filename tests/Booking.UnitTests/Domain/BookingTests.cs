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
}
