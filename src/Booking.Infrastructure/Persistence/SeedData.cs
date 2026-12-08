using Booking.Domain.Guests;
using Booking.Domain.Hotels;
using Booking.Domain.Rooms;

namespace Booking.Infrastructure.Persistence;

/// <summary>
/// Reference and demo data applied by the initial migration (F-10). Changing it later needs a
/// new migration; merged migrations are never edited.
/// </summary>
public static class SeedData
{
    /// <summary>Guest id of demo user <c>guest1</c> (F-11, ADR 0014; matches the OpenAPI examples).</summary>
    public static readonly Guid DemoGuest1Id = Guid.Parse("0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3");

    /// <summary>Guest id of demo user <c>guest2</c>.</summary>
    public static readonly Guid DemoGuest2Id = Guid.Parse("0193f1c2-9a7b-7c3d-8e5f-6a7b8c9d0e1f");

    /// <summary>The second demo hotel (F-72).</summary>
    public const int RedSeaResortId = 2;

    /// <summary>
    /// F-72: the hotels of the group. Both are in Israel's zone, the zone Analytics and Loyalty use for hotel days
    /// (RR-40). A hotel in another zone needs those services to read the zone per hotel first.
    /// </summary>
    public static IReadOnlyList<Hotel> Hotels { get; } =
    [
        new(Hotel.DefaultId, "Grand Hotel", "Tel Aviv", "Asia/Jerusalem"),
        new(RedSeaResortId, "Red Sea Resort", "Eilat", "Asia/Jerusalem"),
    ];

    /// <summary>
    /// The Grand Hotel: 4 Standard (1st floor), 4 Deluxe (2nd), 4 Suite (3rd). F-72: the Red Sea Resort (ids 13-20):
    /// 3 Standard, 3 Deluxe, 2 Suite, reusing the Grand Hotel's numbers since numbers are unique per hotel only.
    /// </summary>
    public static IReadOnlyList<Room> Rooms { get; } =
    [
        new(1, "101", RoomType.Standard),
        new(2, "102", RoomType.Standard),
        new(3, "103", RoomType.Standard),
        new(4, "104", RoomType.Standard),
        new(5, "201", RoomType.Deluxe),
        new(6, "202", RoomType.Deluxe),
        new(7, "203", RoomType.Deluxe),
        new(8, "204", RoomType.Deluxe),
        new(9, "301", RoomType.Suite),
        new(10, "302", RoomType.Suite),
        new(11, "303", RoomType.Suite),
        new(12, "304", RoomType.Suite),
        new(13, "101", RoomType.Standard, hotelId: RedSeaResortId),
        new(14, "102", RoomType.Standard, hotelId: RedSeaResortId),
        new(15, "103", RoomType.Standard, hotelId: RedSeaResortId),
        new(16, "201", RoomType.Deluxe, hotelId: RedSeaResortId),
        new(17, "202", RoomType.Deluxe, hotelId: RedSeaResortId),
        new(18, "203", RoomType.Deluxe, hotelId: RedSeaResortId),
        new(19, "301", RoomType.Suite, hotelId: RedSeaResortId),
        new(20, "302", RoomType.Suite, hotelId: RedSeaResortId),
    ];

    /// <summary>Fictional demo guests (reserved <c>.example</c> domain and 555-01xx numbers).</summary>
    public static IReadOnlyList<Guest> Guests { get; } =
    [
        Guest.Create(DemoGuest1Id, "Avery", "Demo", "guest1@grandhotel.example", "+1-202-555-0101"),
        Guest.Create(DemoGuest2Id, "Jordan", "Demo", "guest2@grandhotel.example", "+1-202-555-0102"),
    ];
}
