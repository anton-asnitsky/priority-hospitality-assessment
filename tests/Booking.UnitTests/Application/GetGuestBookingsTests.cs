using Booking.Application.Bookings;
using Booking.Application.Security;
using Booking.Application.Validation;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.UnitTests.Application;

public class GetGuestBookingsTests
{
    private static readonly DateOnly Today = new(2027, 1, 1);
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Guest1 = Guid.CreateVersion7();
    private static readonly Guid Guest2 = Guid.CreateVersion7();

    [Fact]
    public async Task Owner_gets_their_bookings_newest_check_in_first()
    {
        var store = StoreWithBookings();

        var result = await ListAsync(store, Guest(Guest1), new GetGuestBookings(Guest1));

        result.Value.TotalCount.ShouldBe(3);
        result.Value.Items.Select(b => b.CheckIn.Day).ShouldBe([20, 15, 10]);
        result.Value.Items.ShouldAllBe(b => b.GuestId == Guest1);
        result.Value.Page.ShouldBe(1);
        result.Value.PageSize.ShouldBe(20);
    }

    [Fact]
    public async Task Status_filter_and_paging_reach_the_query()
    {
        var store = StoreWithBookings();

        var result = await ListAsync(store, new FakeUser(UserRole.Staff, null), new GetGuestBookings(Guest1, BookingStatus.Confirmed, Page: 2, PageSize: 1));

        store.LastQuery.ShouldBe((Guest1, BookingStatus.Confirmed, 1, 1));
        result.Value.TotalCount.ShouldBe(2);
        result.Value.Items.ShouldHaveSingleItem().CheckIn.Day.ShouldBe(10);
    }

    [Fact]
    public async Task F72_staff_list_only_their_hotels_and_a_filter_never_widens_that()
    {
        var store = StoreWithBookings();
        var hotel2 = new FakeUser(UserRole.Staff, null, Hotels: [2]);

        (await ListAsync(store, hotel2, new GetGuestBookings(Guest1))).Value.TotalCount.ShouldBe(0);
        store.LastHotelIds.ShouldBe([2]);
        await ListAsync(store, hotel2, new GetGuestBookings(Guest1, HotelId: 1));
        store.LastHotelIds.ShouldBeEmpty();
        await ListAsync(store, new FakeUser(UserRole.Admin, null), new GetGuestBookings(Guest1, HotelId: 1));
        store.LastHotelIds.ShouldBe([1]);
        await ListAsync(store, new FakeUser(UserRole.Admin, null), new GetGuestBookings(Guest1));
        store.LastHotelIds.ShouldBeNull();
        (await ListAsync(store, new FakeUser(UserRole.Staff, null, Hotels: []), new GetGuestBookings(Guest1))).Error.ShouldBe(BookingErrors.NotYourBooking);
    }

    [Fact]
    public async Task Another_guest_is_forbidden_without_revealing_whether_the_id_exists()
    {
        var store = StoreWithBookings();

        var existing = await ListAsync(store, Guest(Guest2), new GetGuestBookings(Guest1));
        var unknown = await ListAsync(store, Guest(Guest2), new GetGuestBookings(Guid.CreateVersion7()));

        existing.Error.ShouldBe(BookingErrors.NotYourBooking);
        unknown.Error.ShouldBe(BookingErrors.NotYourBooking);
        store.LastQuery.ShouldBeNull();
    }

    [Fact]
    public async Task Staff_asking_for_an_unknown_guest_get_404()
    {
        var result = await ListAsync(StoreWithBookings(), new FakeUser(UserRole.Admin, null), new GetGuestBookings(Guid.CreateVersion7()));

        result.Error.ShouldBe(BookingErrors.GuestNotFound);
    }

    [Theory]
    [InlineData(0, 20, "page")]
    [InlineData(10_001, 20, "page")]
    [InlineData(1, 0, "pageSize")]
    [InlineData(1, 101, "pageSize")]
    public async Task Paging_outside_the_limits_is_a_field_error(int page, int pageSize, string field)
    {
        var store = StoreWithBookings();

        var result = await ListAsync(store, Guest(Guest1), new GetGuestBookings(Guest1, null, page, pageSize));

        result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldHaveSingleItem().Field.ShouldBe(field);
        store.LastQuery.ShouldBeNull();
    }

    private static FakeBookingStore StoreWithBookings()
    {
        var store = new FakeBookingStore(Guest1, Guest2);
        foreach (var day in new[] { 10, 20, 15 })
        {
            store.Add(BookingEntity.Create(Guest1, 6, StayPeriod.Create(new DateOnly(2027, 1, day), new DateOnly(2027, 1, day + 2)).Value, 200m, Now));
        }

        store.Add(BookingEntity.Create(Guest2, 7, StayPeriod.Create(new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 12)).Value, 200m, Now));
        store.Added.Single(b => b.CheckIn.Day == 20).Cancel(Today, Now).IsSuccess.ShouldBeTrue();
        return store;
    }

    private static Task<Result<BookingPage>> ListAsync(FakeBookingStore store, ICurrentUser user, GetGuestBookings query) =>
        BookingHarness.HandleAsync<GetGuestBookings, BookingPage>(store, user, Today, query);

    private static FakeUser Guest(Guid guestId) => new(UserRole.Guest, guestId);
}
