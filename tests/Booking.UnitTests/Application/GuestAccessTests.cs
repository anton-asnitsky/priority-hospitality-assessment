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

    private sealed record FakeUser(UserRole? Role, Guid? GuestId, bool IsAuthenticated = true) : ICurrentUser
    {
        public Guid? UserId { get; } = Guid.CreateVersion7();
    }
}
