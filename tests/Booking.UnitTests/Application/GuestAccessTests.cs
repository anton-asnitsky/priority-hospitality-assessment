using Booking.Application.Security;

namespace Booking.UnitTests.Application;

public class GuestAccessTests
{
    private static readonly Guid Own = Guid.CreateVersion7();
    private static readonly Guid Other = Guid.CreateVersion7();

    [Fact]
    public void Guest_reaches_only_their_own_data()
    {
        var guest = new FakeUser(UserRole.Guest, Own);

        GuestAccess.CanAccess(guest, Own).ShouldBeTrue();
        GuestAccess.CanAccess(guest, Other).ShouldBeFalse();
    }

    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.Admin)]
    public void Staff_and_admin_reach_every_guest(UserRole role)
    {
        GuestAccess.CanAccess(new FakeUser(role, null), Other).ShouldBeTrue();
    }

    [Fact]
    public void F72_staff_reach_only_the_bookings_of_their_hotels()
    {
        var hotel2 = new FakeUser(UserRole.Staff, null, Hotels: [2]);
        var admin = new FakeUser(UserRole.Admin, null);

        GuestAccess.CanAccessBooking(hotel2, Other, hotelId: 2).ShouldBeTrue();
        GuestAccess.CanAccessBooking(hotel2, Other, hotelId: 1).ShouldBeFalse();
        GuestAccess.CanAccessBooking(admin, Other, hotelId: 1).ShouldBeTrue();
        GuestAccess.CanAccessBooking(new FakeUser(UserRole.Guest, Own), Own, hotelId: 2).ShouldBeTrue();
        GuestAccess.CanAccessBooking(new FakeUser(UserRole.Guest, Own), Other, hotelId: 2).ShouldBeFalse();
        GuestAccess.HotelScope(hotel2).ShouldBe([2]);
        GuestAccess.HotelScope(admin).ShouldBeNull();
    }

    [Fact]
    public void F72_staff_without_hotels_reach_nothing()
    {
        var none = new FakeUser(UserRole.Staff, null, Hotels: []);

        GuestAccess.CanAccess(none, Other).ShouldBeFalse();
        GuestAccess.CanAccessBooking(none, Other, hotelId: 1).ShouldBeFalse();
        GuestAccess.WorksAt(none, 1).ShouldBeFalse();
    }

    [Fact]
    public void Guest_token_without_guest_id_reaches_nothing()
    {
        GuestAccess.CanAccess(new FakeUser(UserRole.Guest, null), Own).ShouldBeFalse();
    }

    [Fact]
    public void Anonymous_caller_reaches_nothing()
    {
        GuestAccess.CanAccess(new FakeUser(null, null, IsAuthenticated: false), Own).ShouldBeFalse();
        Should.Throw<ArgumentNullException>(() => GuestAccess.CanAccess(null!, Own));
    }

    private sealed record FakeUser(UserRole? Role, Guid? GuestId, bool IsAuthenticated = true, IReadOnlyList<int>? Hotels = null) : ICurrentUser
    {
        public Guid? UserId { get; } = Guid.CreateVersion7();

        public IReadOnlyList<int> HotelIds => Hotels ?? (Role == UserRole.Staff ? [1] : []);
    }
}
