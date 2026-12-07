using Booking.Application.Bookings;
using Booking.Application.Security;
using Booking.Application.Validation;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using Booking.Domain.Rooms;

namespace Booking.UnitTests.Application;

public class CreateBookingTests
{
    private static readonly DateOnly Today = new(2027, 1, 1);
    private static readonly Guid Guest1 = Guid.CreateVersion7();
    private static readonly Guid Guest2 = Guid.CreateVersion7();
    private static readonly CreateBooking Valid = new(6, new(2027, 1, 10), new(2027, 1, 13));

    [Fact]
    public async Task Guest_books_for_themself_at_the_quoted_price()
    {
        var store = new FakeBookingStore(Guest1, Guest2);

        var result = await HandleAsync(store, User(UserRole.Guest, Guest1), Valid);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldSatisfyAllConditions(
            b => b.GuestId.ShouldBe(Guest1),
            b => b.RoomNumber.ShouldBe("202"),
            b => b.RoomType.ShouldBe(RoomType.Deluxe),
            b => b.Nights.ShouldBe(3),
            b => b.TotalAmount.ShouldBe(300m),
            b => b.Currency.ShouldBe("USD"),
            b => b.Status.ShouldBe(BookingStatus.Confirmed));
        store.Added.ShouldHaveSingleItem().Id.ShouldBe(result.Value.Id);
        store.Saves.ShouldBe(1);
    }

    [Fact]
    public async Task Guest_naming_another_guest_is_forbidden()
    {
        var store = new FakeBookingStore(Guest1, Guest2);

        var result = await HandleAsync(store, User(UserRole.Guest, Guest1), Valid with { GuestId = Guest2 });

        result.Error.Type.ShouldBe(ErrorType.Forbidden);
        store.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Guest_may_repeat_their_own_id()
    {
        var result = await HandleAsync(new FakeBookingStore(Guest1, Guest2), User(UserRole.Guest, Guest1), Valid with { GuestId = Guest1 });

        result.IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.Admin)]
    public async Task Staff_book_for_an_existing_guest(UserRole role)
    {
        var result = await HandleAsync(new FakeBookingStore(Guest1, Guest2), User(role, null), Valid with { GuestId = Guest2 });

        result.Value.GuestId.ShouldBe(Guest2);
    }

    [Fact]
    public async Task Staff_must_name_a_guest()
    {
        var result = await HandleAsync(new FakeBookingStore(Guest1, Guest2), User(UserRole.Staff, null), Valid);

        result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldHaveSingleItem().Field.ShouldBe("guestId");
    }

    [Fact]
    public async Task Staff_naming_an_unknown_guest_get_404()
    {
        var result = await HandleAsync(new FakeBookingStore(Guest1, Guest2), User(UserRole.Staff, null), Valid with { GuestId = Guid.CreateVersion7() });

        result.Error.ShouldBe(BookingErrors.GuestNotFound);
    }

    [Fact]
    public async Task Unknown_room_is_not_found()
    {
        var result = await HandleAsync(new FakeBookingStore(Guest1, Guest2), User(UserRole.Guest, Guest1), Valid with { RoomId = 99 });

        result.Error.ShouldBe(BookingErrors.RoomNotFound);
    }

    [Fact]
    public async Task Room_in_maintenance_is_unavailable()
    {
        var result = await HandleAsync(new FakeBookingStore(Guest1, Guest2), User(UserRole.Guest, Guest1), Valid with { RoomId = 12 });

        result.Error.Code.ShouldBe("room_unavailable");
    }

    [Fact]
    public async Task Invalid_dates_never_reach_the_store()
    {
        var store = new FakeBookingStore(Guest1, Guest2);

        var result = await HandleAsync(store, User(UserRole.Guest, Guest1), Valid with { CheckOut = Valid.CheckIn });

        result.Error.ShouldBeOfType<ValidationError>();
        store.Saves.ShouldBe(0);
    }

    private static Task<Result<BookingDto>> HandleAsync(FakeBookingStore store, ICurrentUser user, CreateBooking command) =>
        BookingHarness.HandleAsync<CreateBooking>(store, user, Today, command);

    private static FakeUser User(UserRole role, Guid? guestId) => new(role, guestId);
}
