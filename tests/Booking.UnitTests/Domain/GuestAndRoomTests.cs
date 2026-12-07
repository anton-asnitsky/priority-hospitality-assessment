using Booking.Domain.Guests;
using Booking.Domain.Rooms;

namespace Booking.UnitTests.Domain;

public class GuestAndRoomTests
{
    [Fact]
    public void Registered_guest_gets_a_uuid_v7_and_a_normalised_email()
    {
        var guest = Guest.Register(" Ada ", "Lovelace", " Ada@Example.COM ", "+1-202-555-0100");

        guest.Id.Version.ShouldBe(7);
        guest.FirstName.ShouldBe("Ada");
        guest.LastName.ShouldBe("Lovelace");
        guest.Email.ShouldBe("ada@example.com");
        guest.Phone.ShouldBe("+1-202-555-0100");
    }

    [Fact]
    public void Guest_needs_an_id_and_every_field()
    {
        Should.Throw<ArgumentException>(() => Guest.Create(Guid.Empty, "A", "B", "a@b.example", "1"));
        Should.Throw<ArgumentException>(() => Guest.Register(" ", "B", "a@b.example", "1"));
        Should.Throw<ArgumentOutOfRangeException>(() => Guest.Register(new string('x', Guest.NameMaxLength + 1), "B", "a@b.example", "1"));
    }

    [Fact]
    public void Only_active_rooms_are_bookable()
    {
        new Room(1, "101", RoomType.Standard).IsBookable.ShouldBeTrue();
        new Room(2, "102", RoomType.Standard, RoomStatus.Maintenance).IsBookable.ShouldBeFalse();
    }

    [Fact]
    public void Room_needs_a_positive_id_and_a_short_number()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new Room(0, "101", RoomType.Suite));
        Should.Throw<ArgumentException>(() => new Room(1, "", RoomType.Suite));
        Should.Throw<ArgumentOutOfRangeException>(() => new Room(1, new string('9', Room.RoomNumberMaxLength + 1), RoomType.Suite));
    }
}
