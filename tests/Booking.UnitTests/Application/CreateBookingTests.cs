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
        store.Added.Single().PriceSource.ShouldBe(PriceSource.PricingService);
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
    public async Task F72_staff_book_on_behalf_only_at_their_own_hotels()
    {
        var store = new FakeBookingStore(Guest1, Guest2);
        var hotel2Staff = new FakeUser(UserRole.Staff, null, Hotels: [2]);

        var elsewhere = await HandleAsync(store, hotel2Staff, Valid with { GuestId = Guest2 });
        var own = await HandleAsync(store, hotel2Staff, Valid with { GuestId = Guest2, RoomId = 16, HotelId = 2 });

        elsewhere.Error.ShouldBe(BookingErrors.NotYourHotel);
        own.Value.HotelId.ShouldBe(2);
        store.Added.ShouldHaveSingleItem().HotelId.ShouldBe(2);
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

    [Fact]
    public async Task A_retry_with_the_same_key_returns_the_first_booking_without_saving_again()
    {
        var store = new FakeBookingStore(Guest1);
        var user = User(UserRole.Guest, Guest1);
        var command = Valid with { IdempotencyKey = Guid.NewGuid() };

        var first = await HandleAsync(store, user, command);
        var retry = await HandleAsync(store, user, command);

        retry.Value.ShouldBe(first.Value);
        store.Added.Count.ShouldBe(1);
        store.Saves.ShouldBe(1);
    }

    [Fact]
    public async Task The_same_key_with_another_request_is_unprocessable()
    {
        var store = new FakeBookingStore(Guest1);
        var user = User(UserRole.Guest, Guest1);
        var key = Guid.NewGuid();
        await HandleAsync(store, user, Valid with { IdempotencyKey = key });

        var other = await HandleAsync(store, user, Valid with { CheckOut = new(2027, 1, 14), IdempotencyKey = key });

        other.Error.ShouldBe(BookingErrors.IdempotencyKeyReused);
        other.Error.Type.ShouldBe(ErrorType.Unprocessable);
        store.Added.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_replay_is_authorised_again_for_the_callers_current_role()
    {
        var store = new FakeBookingStore(Guest1, Guest2);
        var staff = User(UserRole.Staff, null);
        var command = Valid with { GuestId = Guest1, IdempotencyKey = Guid.NewGuid() };
        (await HandleAsync(store, staff, command)).IsSuccess.ShouldBeTrue();

        // The same account, now a guest with another guest id, retries within 24 h.
        var demoted = staff with { Role = UserRole.Guest, GuestId = Guest2 };
        var replay = await HandleAsync(store, demoted, command);

        replay.Error.Type.ShouldBe(ErrorType.Forbidden);
    }

    [Fact]
    public void The_request_hash_covers_every_field_but_the_key()
    {
        var hash = Valid.RequestHash();

        hash.ShouldMatch("^[0-9a-f]{64}$");
        (Valid with { IdempotencyKey = Guid.NewGuid() }).RequestHash().ShouldBe(hash);
        (Valid with { RoomId = 7 }).RequestHash().ShouldNotBe(hash);
        (Valid with { CheckIn = new(2027, 1, 11) }).RequestHash().ShouldNotBe(hash);
        (Valid with { CheckOut = new(2027, 1, 14) }).RequestHash().ShouldNotBe(hash);
        (Valid with { GuestId = Guest1 }).RequestHash().ShouldNotBe(hash);
        (Valid with { HotelId = 2 }).RequestHash().ShouldNotBe(hash);
    }

    [Fact]
    public void F72_the_request_hash_of_the_default_hotel_is_the_hash_from_before_hotels()
    {
        // Keys stored before F-72 hashed room|checkIn|checkOut|guestId; a retry under them must still replay.
        var canonical = "6|2027-01-10|2027-01-13|";
        var before = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical)));

        Valid.RequestHash().ShouldBe(before);
    }

    [Fact]
    public async Task F72_a_room_of_the_named_hotel_is_booked_in_that_hotel()
    {
        var store = new FakeBookingStore(Guest1);

        var result = await HandleAsync(store, User(UserRole.Guest, Guest1), Valid with { RoomId = 16, HotelId = 2 });

        result.IsSuccess.ShouldBeTrue();
        result.Value.HotelId.ShouldBe(2);
        store.Added.ShouldHaveSingleItem().HotelId.ShouldBe(2);
    }

    [Fact]
    public async Task F72_a_room_of_another_hotel_is_not_found()
    {
        // No hotelId is the Grand Hotel; room 16 is the Red Sea Resort's.
        var store = new FakeBookingStore(Guest1);

        (await HandleAsync(store, User(UserRole.Guest, Guest1), Valid with { RoomId = 16 })).Error.ShouldBe(BookingErrors.RoomNotFound);
        (await HandleAsync(store, User(UserRole.Guest, Guest1), Valid with { HotelId = 2 })).Error.ShouldBe(BookingErrors.RoomNotFound);
        store.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task F72_an_unknown_hotel_is_a_field_error()
    {
        var result = await HandleAsync(new FakeBookingStore(Guest1), User(UserRole.Guest, Guest1), Valid with { HotelId = 9 });

        result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.Field.ShouldBe("hotelId"),
            e => e.Code.ShouldBe("unknown_hotel"));
    }

    private static Task<Result<BookingDto>> HandleAsync(FakeBookingStore store, ICurrentUser user, CreateBooking command) =>
        BookingHarness.HandleAsync<CreateBooking>(store, user, Today, command);

    private static FakeUser User(UserRole role, Guid? guestId) => new(role, guestId);
}
