using Booking.Domain.Rooms;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Booking.IntegrationTests.Persistence;

[Collection(PostgresTestGroup.Name)]
public class MigrationTests(PostgresFixture database)
{
    [Fact]
    public async Task Seed_contains_the_Grand_Hotel_rooms()
    {
        await using var context = database.CreateAppContext();

        var rooms = await context.Rooms.AsNoTracking().Where(room => room.HotelId == Room.DefaultHotelId).ToListAsync(TestContext.Current.CancellationToken);

        rooms.Count.ShouldBe(12);
        rooms.Count(room => room.RoomType == RoomType.Standard).ShouldBe(4);
        rooms.Count(room => room.RoomType == RoomType.Deluxe).ShouldBe(4);
        rooms.Count(room => room.RoomType == RoomType.Suite).ShouldBe(4);
        rooms.ShouldAllBe(room => room.Status == RoomStatus.Active);
        rooms.Select(room => room.Id).ShouldBe(Enumerable.Range(1, 12), ignoreOrder: true);
    }

    [Fact]
    public async Task F72_seed_contains_the_hotels_and_the_Red_Sea_Resort_rooms()
    {
        await using var context = database.CreateAppContext();

        var hotels = await context.Hotels.AsNoTracking().OrderBy(h => h.Id).Select(h => new { h.Id, h.Name, h.TimeZone }).ToListAsync(TestContext.Current.CancellationToken);
        var redSea = await context.Rooms.AsNoTracking().Where(room => room.HotelId == SeedData.RedSeaResortId).ToListAsync(TestContext.Current.CancellationToken);

        hotels.Select(h => (h.Id, h.Name, h.TimeZone)).ShouldBe([(1, "Grand Hotel", "Asia/Jerusalem"), (2, "Red Sea Resort", "Asia/Jerusalem")]);
        redSea.Select(room => room.Id).ShouldBe(Enumerable.Range(13, 8), ignoreOrder: true);
        redSea.Count(room => room.RoomType == RoomType.Standard).ShouldBe(3);
        redSea.Count(room => room.RoomType == RoomType.Deluxe).ShouldBe(3);
        redSea.Count(room => room.RoomType == RoomType.Suite).ShouldBe(2);
        redSea.ShouldAllBe(room => room.Status == RoomStatus.Active);
    }

    [Fact]
    public async Task Seed_contains_the_demo_guests_with_fixed_ids()
    {
        await using var context = database.CreateAppContext();

        var ids = await context.Guests.AsNoTracking().Select(guest => guest.Id).ToListAsync(TestContext.Current.CancellationToken);

        ids.ShouldContain(SeedData.DemoGuest1Id);
        ids.ShouldContain(SeedData.DemoGuest2Id);
    }

    [Fact]
    public async Task Model_has_no_changes_missing_from_the_migrations()
    {
        await using var context = database.CreateMigratorContext();

        context.Database.HasPendingModelChanges().ShouldBeFalse();
        (await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Down_reverts_cleanly_and_up_reapplies()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = database.CreateMigratorContext();
        var migrator = context.GetService<IMigrator>();

        // F-72: the rollback refuses to drop bookings outside the Grand Hotel; an operator archives them first.
        // Checked first: a rollback past AddHotels would otherwise remove the Red Sea Resort rooms before it.
        await using (var writer = database.CreateWriterContext())
        {
            var stay = Booking.Domain.Bookings.StayPeriod.Create(new DateOnly(2031, 3, 1), new DateOnly(2031, 3, 2)).Value;
            writer.Add(Booking.Domain.Bookings.Booking.Create(SeedData.DemoGuest2Id, 20, stay, 100m, DateTimeOffset.UtcNow, hotelId: 2));
            await writer.SaveChangesAsync(ct);
        }

        var kept = await Should.ThrowAsync<Npgsql.PostgresException>(() => migrator.MigrateAsync("AddGuestPreferences", cancellationToken: ct));
        kept.SqlState.ShouldBe("P0001");
        kept.MessageText.ShouldContain("bookings exist outside hotel 1");
        await context.Database.ExecuteSqlAsync($"""
            DELETE FROM read."RoomNightOccupancy" WHERE "BookingId" IN (SELECT "Id" FROM "Bookings" WHERE "HotelId" <> 1);
            DELETE FROM read."GuestBookingHistory" WHERE "BookingId" IN (SELECT "Id" FROM "Bookings" WHERE "HotelId" <> 1);
            DELETE FROM "Bookings" WHERE "HotelId" <> 1;
            """, ct);

        // F-62: nor does it drop erasure tombstones; an operator exports and clears them first.
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "ErasedGuests" ("GuestId", "ErasedAt") VALUES ({Guid.CreateVersion7()}, now()) ON CONFLICT DO NOTHING""", ct);
        var refused = await Should.ThrowAsync<Npgsql.PostgresException>(() => migrator.MigrateAsync("AddReadModels", cancellationToken: ct));
        refused.SqlState.ShouldBe("P0001");
        await context.Database.ExecuteSqlAsync($"""DELETE FROM "ErasedGuests" """, ct);

        await migrator.MigrateAsync(Migration.InitialDatabase, cancellationToken: ct);

        (await ObjectsLeftAsync(context, ct)).ShouldBe(["__EFMigrationsHistory"]);

        await migrator.MigrateAsync(cancellationToken: ct);

        (await context.Rooms.CountAsync(ct)).ShouldBe(20);
        (await context.Hotels.CountAsync(ct)).ShouldBe(2);
    }

    /// <summary>Tables, sequences, views, functions and non-default schemas owned by the migrator.</summary>
    private static async Task<List<string>> ObjectsLeftAsync(BookingDbContext context, CancellationToken ct) =>
        await context.Database.SqlQuery<string>($"""
            SELECT c.relname AS "Value"
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast') AND c.relkind IN ('r', 'S', 'v', 'm')
            UNION ALL
            SELECT p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema')
            UNION ALL
            SELECT nspname FROM pg_namespace
            WHERE nspname NOT IN ('public', 'pg_catalog', 'information_schema', 'pg_toast') AND nspname NOT LIKE 'pg_temp%' AND nspname NOT LIKE 'pg_toast_temp%'
            """).ToListAsync(ct);
}
