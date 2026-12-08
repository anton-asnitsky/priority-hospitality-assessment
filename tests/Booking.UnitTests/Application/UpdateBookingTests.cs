using Booking.Application.Bookings;
using Booking.Application.Security;
using Booking.Application.Validation;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.UnitTests.Application;

public class UpdateBookingTests
{
    private static readonly DateOnly Today = new(2027, 1, 1);
    private static readonly Guid Guest1 = Guid.CreateVersion7();
    private static readonly Guid Guest2 = Guid.CreateVersion7();

    [Fact]
    public async Task Owner_changes_room_and_dates_and_the_total_is_recalculated()
    {
        var (store, booking) = StoreWithBooking();

        var result = await UpdateAsync(store, Guest(Guest1), new UpdateBooking(booking.Id, 7, new(2027, 1, 11), new(2027, 1, 15)));

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldSatisfyAllConditions(
            b => b.RoomId.ShouldBe(7),
            b => b.RoomNumber.ShouldBe("203"),
            b => b.Nights.ShouldBe(4),
            b => b.TotalAmount.ShouldBe(400m));
        store.Saves.ShouldBe(1);
        var updated = booking.DomainEvents.OfType<BookingUpdated>().ShouldHaveSingleItem();
        updated.Previous.ShouldBe(new BookingStay(6, new(2027, 1, 10), new(2027, 1, 13), 300m));
        updated.Current.ShouldBe(new BookingStay(7, new(2027, 1, 11), new(2027, 1, 15), 400m, PriceSource: PriceSource.PricingService));
    }

    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.Admin)]
    public async Task Staff_change_any_booking(UserRole role)
    {
        var (store, booking) = StoreWithBooking();

        var result = await UpdateAsync(store, new FakeUser(role, null), new UpdateBooking(booking.Id, 6, new(2027, 1, 10), new(2027, 1, 12)));

        result.Value.TotalAmount.ShouldBe(200m);
    }

    [Fact]
    public async Task Another_guest_is_forbidden_and_nothing_changes()
    {
        var (store, booking) = StoreWithBooking();

        var result = await UpdateAsync(store, Guest(Guest2), new UpdateBooking(booking.Id, 7, new(2027, 1, 11), new(2027, 1, 15)));

        result.Error.Type.ShouldBe(ErrorType.Forbidden);
        booking.RoomId.ShouldBe(6);
        store.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Unknown_booking_is_not_found()
    {
        var result = await UpdateAsync(new FakeBookingStore(), Guest(Guest1), new UpdateBooking(Guid.CreateVersion7(), 6, new(2027, 1, 10), new(2027, 1, 12)));

        result.Error.ShouldBe(BookingErrors.BookingNotFound);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public async Task Booking_is_not_modifiable_from_its_check_in_day(int day)
    {
        var (store, booking) = StoreWithBooking();

        // Check-in is on 10 January; the 9th is the last day for changes (D-09: hotel's today).
        var result = await BookingHarness.HandleAsync(store, Guest(Guest1), new DateOnly(2027, 1, day), new UpdateBooking(booking.Id, 6, new(2027, 1, 12), new(2027, 1, 14)));

        result.Error.ShouldBe(BookingDomainErrors.NotModifiable);
        store.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Unknown_or_unbookable_room_is_rejected()
    {
        var (store, booking) = StoreWithBooking();

        var unknown = await UpdateAsync(store, Guest(Guest1), new UpdateBooking(booking.Id, 99, new(2027, 1, 10), new(2027, 1, 12)));
        var maintenance = await UpdateAsync(store, Guest(Guest1), new UpdateBooking(booking.Id, 12, new(2027, 1, 10), new(2027, 1, 12)));

        unknown.Error.ShouldBe(BookingErrors.RoomNotFound);
        maintenance.Error.Code.ShouldBe("room_unavailable");
        store.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task New_dates_are_validated_like_a_new_booking()
    {
        var (store, booking) = StoreWithBooking();

        var result = await UpdateAsync(store, Guest(Guest1), new UpdateBooking(booking.Id, 6, new(2026, 12, 20), new(2026, 12, 22)));

        result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldContain(e => e.Code == StayDateCodes.CheckInInPast);
        store.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Get_returns_the_booking_to_its_guest_and_staff_only()
    {
        var (store, booking) = StoreWithBooking();

        var own = await BookingHarness.HandleAsync(store, Guest(Guest1), Today, new GetBooking(booking.Id));
        var staff = await BookingHarness.HandleAsync(store, new FakeUser(UserRole.Staff, null), Today, new GetBooking(booking.Id));
        var other = await BookingHarness.HandleAsync(store, Guest(Guest2), Today, new GetBooking(booking.Id));
        var unknown = await BookingHarness.HandleAsync(store, Guest(Guest1), Today, new GetBooking(Guid.CreateVersion7()));

        own.Value.Id.ShouldBe(booking.Id);
        own.Value.RoomNumber.ShouldBe("202");
        staff.IsSuccess.ShouldBeTrue();
        other.Error.Type.ShouldBe(ErrorType.Forbidden);
        unknown.Error.ShouldBe(BookingErrors.BookingNotFound);
    }

    [Fact]
    public async Task F72_staff_of_another_hotel_are_forbidden_and_nothing_changes()
    {
        var (store, booking) = StoreWithBooking();

        var result = await UpdateAsync(store, new FakeUser(UserRole.Staff, null, Hotels: [2]), new UpdateBooking(booking.Id, 7, new(2027, 1, 11), new(2027, 1, 15)));

        result.Error.Type.ShouldBe(ErrorType.Forbidden);
        booking.RoomId.ShouldBe(6);
        store.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task F72_a_booking_cannot_move_to_a_room_of_another_hotel()
    {
        var (store, booking) = StoreWithBooking();

        var result = await UpdateAsync(store, Guest(Guest1), new UpdateBooking(booking.Id, 16, new(2027, 1, 10), new(2027, 1, 13)));

        result.Error.ShouldBe(BookingErrors.RoomNotFound);
        booking.RoomId.ShouldBe(6);
        booking.HotelId.ShouldBe(1);
        store.Saves.ShouldBe(0);
    }

    private static (FakeBookingStore Store, BookingEntity Booking) StoreWithBooking()
    {
        var store = new FakeBookingStore(Guest1, Guest2);
        var stay = StayPeriod.Create(new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 13)).Value;
        var booking = BookingEntity.Create(Guest1, 6, stay, 300m, new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero));
        booking.ClearDomainEvents();
        store.Add(booking);
        return (store, booking);
    }

    private static Task<Result<BookingDto>> UpdateAsync(FakeBookingStore store, ICurrentUser user, UpdateBooking command) =>
        BookingHarness.HandleAsync(store, user, Today, command);

    private static FakeUser Guest(Guid guestId) => new(UserRole.Guest, guestId);
}
