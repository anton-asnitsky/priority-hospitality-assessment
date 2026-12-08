using Loyalty.Api.Application;

namespace Loyalty.UnitTests;

public class LoyaltyAccessTests
{
    private static readonly LoyaltyCaller Owner = new(LoyaltyCaller.Guest, Samples.GuestId);
    private static readonly LoyaltyCaller OtherGuest = new(LoyaltyCaller.Guest, Guid.CreateVersion7());
    private static readonly LoyaltyCaller GuestWithoutId = new(LoyaltyCaller.Guest, null);
    private static readonly LoyaltyCaller Staff = new(LoyaltyCaller.Staff, null);
    private static readonly LoyaltyCaller Admin = new(LoyaltyCaller.Admin, null);
    private static readonly LoyaltyCaller Unknown = new("Auditor", null);

    [Fact]
    public void The_owner_staff_and_admins_read_a_member()
    {
        LoyaltyAccess.CanRead(Owner, Samples.GuestId).ShouldBeTrue();
        LoyaltyAccess.CanRead(Staff, Samples.GuestId).ShouldBeTrue();
        LoyaltyAccess.CanRead(Admin, Samples.GuestId).ShouldBeTrue();
        LoyaltyAccess.CanRead(OtherGuest, Samples.GuestId).ShouldBeFalse();
        LoyaltyAccess.CanRead(GuestWithoutId, Samples.GuestId).ShouldBeFalse();
        LoyaltyAccess.CanRead(Unknown, Samples.GuestId).ShouldBeFalse();
    }

    [Fact]
    public void Only_the_owner_and_admins_export()
    {
        LoyaltyAccess.CanExport(Owner, Samples.GuestId).ShouldBeTrue();
        LoyaltyAccess.CanExport(Admin, Samples.GuestId).ShouldBeTrue();
        LoyaltyAccess.CanExport(Staff, Samples.GuestId).ShouldBeFalse();
        LoyaltyAccess.CanExport(OtherGuest, Samples.GuestId).ShouldBeFalse();
    }

    [Fact]
    public void Only_admins_adjust()
    {
        LoyaltyAccess.CanAdjust(Admin).ShouldBeTrue();
        LoyaltyAccess.CanAdjust(Staff).ShouldBeFalse();
        LoyaltyAccess.CanAdjust(Owner).ShouldBeFalse();
    }
}
