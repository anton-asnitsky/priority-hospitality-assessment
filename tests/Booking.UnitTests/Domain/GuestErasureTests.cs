using Booking.Domain.Guests;

namespace Booking.UnitTests.Domain;

/// <summary>F-62 (ADR 0015 step 2): erasure anonymises in place and raises one id-only event.</summary>
public class GuestErasureTests
{
    private static readonly DateTimeOffset Now = new(2027, 2, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Erase_anonymises_every_personal_field_and_raises_guest_erased()
    {
        var guest = Guest.Register("Ada", "Lovelace", "ada@example.com", "+1-202-555-0100");

        guest.Erase(Now, "Guest");

        guest.FirstName.ShouldBe("Erased");
        guest.LastName.ShouldBe("Guest");
        guest.Email.ShouldBe($"erased+{guest.Id:N}@invalid.local");
        guest.Phone.ShouldBeEmpty();
        guest.ErasedAt.ShouldBe(Now);
        guest.IsErased.ShouldBeTrue();
        guest.DomainEvents.ShouldHaveSingleItem().ShouldBe(new GuestErased(guest.Id, Now, "Guest"));
    }

    [Fact]
    public void A_second_erasure_changes_nothing_and_raises_nothing()
    {
        var guest = Guest.Register("Ada", "Lovelace", "ada@example.com", "+1-202-555-0100");
        guest.Erase(Now, "Guest");
        guest.ClearDomainEvents();

        guest.Erase(Now.AddDays(1), "Admin");

        guest.ErasedAt.ShouldBe(Now);
        guest.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void The_erased_email_is_lower_case_and_unique_per_guest()
    {
        var id = Guid.CreateVersion7();

        Guest.ErasedEmail(id).ShouldBe(Guest.ErasedEmail(id).ToLowerInvariant());
        Guest.ErasedEmail(id).ShouldNotBe(Guest.ErasedEmail(Guid.CreateVersion7()));
    }

    [Fact]
    public void Stream_id_is_guest_and_the_id()
    {
        var id = Guid.CreateVersion7();

        GuestEvents.StreamId(id).ShouldBe($"guest-{id}");
    }
}
