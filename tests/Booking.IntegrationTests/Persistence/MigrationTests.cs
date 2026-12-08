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

        var rooms = await context.Rooms.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);

        rooms.Count.ShouldBe(12);
        rooms.Count(room => room.RoomType == RoomType.Standard).ShouldBe(4);
        rooms.Count(room => room.RoomType == RoomType.Deluxe).ShouldBe(4);
        rooms.Count(room => room.RoomType == RoomType.Suite).ShouldBe(4);
        rooms.ShouldAllBe(room => room.Status == RoomStatus.Active && room.HotelId == Room.DefaultHotelId);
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

        // F-62: the rollback refuses to drop erasure tombstones; an operator exports and clears them first.
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "ErasedGuests" ("GuestId", "ErasedAt") VALUES ({Guid.CreateVersion7()}, now()) ON CONFLICT DO NOTHING""", ct);
        var refused = await Should.ThrowAsync<Npgsql.PostgresException>(() => migrator.MigrateAsync("AddReadModels", cancellationToken: ct));
        refused.SqlState.ShouldBe("P0001");
        await context.Database.ExecuteSqlAsync($"""DELETE FROM "ErasedGuests" """, ct);

        await migrator.MigrateAsync(Migration.InitialDatabase, cancellationToken: ct);

        (await ObjectsLeftAsync(context, ct)).ShouldBe(["__EFMigrationsHistory"]);

        await migrator.MigrateAsync(cancellationToken: ct);

        (await context.Rooms.CountAsync(ct)).ShouldBe(12);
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
