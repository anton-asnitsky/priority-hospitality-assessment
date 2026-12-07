using Booking.Application.Bookings;
using Booking.Application.Security;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.UnitTests.Application;

public class CancelBookingTests
{
    private static readonly DateOnly Today = new(2027, 1, 1);
    private static readonly Guid Guest1 = Guid.CreateVersion7();
    private static readonly Guid Guest2 = Guid.CreateVersion7();

    [Fact]
    public async Task Owner_cancels_and_a_second_cancel_saves_nothing()
    {
        var (store, booking) = StoreWithBooking();

        var first = await CancelAsync(store, Guest(Guest1), booking.Id);
        var second = await CancelAsync(store, Guest(Guest1), booking.Id);

        first.Value.ShouldBeTrue();
        second.Value.ShouldBeFalse();
        booking.Status.ShouldBe(BookingStatus.Cancelled);
        store.Saves.ShouldBe(1);
    }

    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.Admin)]
    public async Task Staff_cancel_any_booking(UserRole role)
    {
        var (store, booking) = StoreWithBooking();

        (await CancelAsync(store, new FakeUser(role, null), booking.Id)).Value.ShouldBeTrue();
    }

    [Fact]
    public async Task Another_guest_is_forbidden_even_for_a_cancelled_booking()
    {
        var (store, booking) = StoreWithBooking();
        await CancelAsync(store, Guest(Guest1), booking.Id);

        var result = await CancelAsync(store, Guest(Guest2), booking.Id);

        result.Error.Type.ShouldBe(ErrorType.Forbidden);
    }

    [Fact]
    public async Task Unknown_booking_is_not_found()
    {
        (await CancelAsync(new FakeBookingStore(), Guest(Guest1), Guid.CreateVersion7())).Error.ShouldBe(BookingErrors.BookingNotFound);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public async Task Booking_cannot_be_cancelled_from_its_check_in_day(int day)
    {
        var (store, booking) = StoreWithBooking();

        var result = await BookingHarness.HandleAsync<CancelBooking, bool>(store, Guest(Guest1), new DateOnly(2027, 1, day), new CancelBooking(booking.Id));

        result.Error.ShouldBe(BookingDomainErrors.NotCancellable);
        store.Saves.ShouldBe(0);
    }

    private static (FakeBookingStore Store, BookingEntity Booking) StoreWithBooking()
    {
        var store = new FakeBookingStore(Guest1, Guest2);
        var stay = StayPeriod.Create(new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 13)).Value;
        var booking = BookingEntity.Create(Guest1, 6, stay, 300m, new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero));
        store.Add(booking);
        return (store, booking);
    }

    private static Task<Result<bool>> CancelAsync(FakeBookingStore store, ICurrentUser user, Guid bookingId) =>
        BookingHarness.HandleAsync<CancelBooking, bool>(store, user, Today, new CancelBooking(bookingId));

    private static FakeUser Guest(Guid guestId) => new(UserRole.Guest, guestId);
}
