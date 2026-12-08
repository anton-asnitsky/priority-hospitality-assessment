using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Booking.IntegrationTests.Persistence;

/// <summary>The runtime role's least-privilege grant matrix (ADR 0018) and the append-only audit log (T-32).</summary>
[Collection(PostgresTestGroup.Name)]
public class GrantMatrixTests(PostgresFixture database)
{
    public static TheoryData<string, string, bool> Matrix => new()
    {
        { "Rooms", "SELECT", true },
        { "Rooms", "INSERT", false },
        { "Rooms", "UPDATE", false },
        { "Rooms", "DELETE", false },
        { "Guests", "SELECT", true },
        { "Guests", "INSERT", true },
        { "Guests", "UPDATE", true },
        { "Guests", "DELETE", false },
        { "Bookings", "SELECT", true },
        { "Bookings", "INSERT", true },
        { "Bookings", "UPDATE", true },
        { "Bookings", "DELETE", false },
        { "AuditLog", "SELECT", true },
        { "AuditLog", "INSERT", true },
        { "AuditLog", "UPDATE", false },
        { "AuditLog", "DELETE", false },
        // F-54: the event store is append-only like the audit log (T-32).
        { "BookingEvents", "SELECT", true },
        { "BookingEvents", "INSERT", true },
        { "BookingEvents", "UPDATE", false },
        { "BookingEvents", "DELETE", false },
        { "BookingEvents", "TRUNCATE", false },
        // F-52: the relay claims (UPDATE), marks published (UPDATE) and deletes published rows after retention.
        { "OutboxMessages", "SELECT", true },
        { "OutboxMessages", "INSERT", true },
        { "OutboxMessages", "UPDATE", true },
        { "OutboxMessages", "DELETE", true },
        // D-08: written with the booking, deleted when expired, never changed.
        { "IdempotencyKeys", "SELECT", true },
        { "IdempotencyKeys", "INSERT", true },
        { "IdempotencyKeys", "UPDATE", false },
        { "IdempotencyKeys", "DELETE", true },
        // F-62: tombstones of erased guests; an erasure is never undone.
        { "ErasedGuests", "SELECT", true },
        { "ErasedGuests", "INSERT", true },
        { "ErasedGuests", "UPDATE", false },
        { "ErasedGuests", "DELETE", false },
        // F-70: a guest replaces or clears their preferences; erasure deletes them (ADR 0015).
        { "GuestPreferences", "SELECT", true },
        { "GuestPreferences", "INSERT", true },
        { "GuestPreferences", "UPDATE", true },
        { "GuestPreferences", "DELETE", true },
        { "GuestPreferences", "TRUNCATE", false },
        // F-72: reference data like Rooms; a new hotel is a migration.
        { "Hotels", "SELECT", true },
        { "Hotels", "INSERT", false },
        { "Hotels", "UPDATE", false },
        { "Hotels", "DELETE", false },
        { "Hotels", "TRUNCATE", false },
        { "__EFMigrationsHistory", "SELECT", false },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Booking_app_has_exactly_the_granted_privileges(string table, string privilege, bool expected)
    {
        await using var context = database.CreateAppContext();

        var actual = await context.Database
            .SqlQuery<bool>($"""SELECT has_table_privilege('booking_app', quote_ident({table}), {privilege}) AS "Value" """)
            .SingleAsync(TestContext.Current.CancellationToken);

        actual.ShouldBe(expected, $"booking_app {privilege} on {table}");
    }

    /// <summary>F-55: the read models in the <c>read</c> schema, kept by the inline projection.</summary>
    public static TheoryData<string, string, bool> ReadModelMatrix => new()
    {
        // A booking change updates its history row; history is never deleted (cancelled rows stay).
        { "GuestBookingHistory", "SELECT", true },
        { "GuestBookingHistory", "INSERT", true },
        { "GuestBookingHistory", "UPDATE", true },
        { "GuestBookingHistory", "DELETE", false },
        // A change or cancellation removes the nights a booking no longer holds; a night never changes owner in place.
        { "RoomNightOccupancy", "SELECT", true },
        { "RoomNightOccupancy", "INSERT", true },
        { "RoomNightOccupancy", "UPDATE", false },
        { "RoomNightOccupancy", "DELETE", true },
    };

    [Theory]
    [MemberData(nameof(ReadModelMatrix))]
    public async Task Booking_app_has_exactly_the_granted_privileges_on_the_read_models(string table, string privilege, bool expected)
    {
        await using var context = database.CreateAppContext();
        var qualified = $"read.{table}";

        var actual = await context.Database
            .SqlQuery<bool>($"""SELECT has_table_privilege('booking_app', quote_ident('read') || '.' || quote_ident({table}), {privilege}) AS "Value" """)
            .SingleAsync(TestContext.Current.CancellationToken);

        actual.ShouldBe(expected, $"booking_app {privilege} on {qualified}");
    }

    [Fact]
    public async Task Booking_app_may_use_the_read_schema_but_not_create_in_it()
    {
        await using var context = database.CreateAppContext();

        var privileges = await context.Database.SqlQuery<string>($"""
            SELECT p AS "Value" FROM unnest(ARRAY['USAGE', 'CREATE']) AS p WHERE has_schema_privilege('booking_app', 'read', p)
            """).ToListAsync(TestContext.Current.CancellationToken);

        privileges.ShouldBe(["USAGE"]);
    }

    [Theory]
    [InlineData("TRUNCATE")]
    [InlineData("REFERENCES")]
    [InlineData("TRIGGER")]
    public async Task Booking_app_has_no_structural_privilege_on_any_table(string privilege)
    {
        await using var context = database.CreateAppContext();

        var tables = await context.Database.SqlQuery<string>($"""
            SELECT c.relname AS "Value" FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname IN ('public', 'read') AND c.relkind = 'r' AND has_table_privilege('booking_app', c.oid, {privilege})
            """).ToListAsync(TestContext.Current.CancellationToken);

        tables.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("public.available_rooms(integer, date, date)")]
    [InlineData("public.outbox_claim(integer, integer)")]
    public async Task Only_the_owner_and_booking_app_may_execute_a_routine(string routine)
    {
        await using var context = database.CreateMigratorContext();

        // PUBLIC (grantee 0) lost its default EXECUTE (ADR 0018 rule 6); any extra grantee fails here.
        var grantees = await context.Database
            .SqlQuery<string>($"""
                SELECT CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END AS "Value"
                FROM pg_proc p, aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
                WHERE p.oid = {routine}::regprocedure AND a.privilege_type = 'EXECUTE'
                """)
            .ToListAsync(TestContext.Current.CancellationToken);

        grantees.ShouldBe(["booking_app", "booking_migrator"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("public.available_rooms(integer, date, date)")]
    [InlineData("public.outbox_claim(integer, integer)")]
    public async Task A_routine_runs_with_the_callers_rights(string routine)
    {
        await using var context = database.CreateMigratorContext();

        var definer = await context.Database
            .SqlQuery<bool>($"""SELECT prosecdef AS "Value" FROM pg_proc WHERE oid = {routine}::regprocedure""")
            .SingleAsync(TestContext.Current.CancellationToken);

        definer.ShouldBeFalse();
    }

    [Fact]
    public async Task Booking_app_cannot_change_the_schema()
    {
        await using var context = database.CreateAppContext();

        var error = await Should.ThrowAsync<PostgresException>(() =>
            context.Database.ExecuteSqlAsync($"CREATE TABLE intruder (id int)", TestContext.Current.CancellationToken));

        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact]
    public async Task Booking_app_can_append_to_the_audit_log_but_not_change_it()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = database.CreateAppContext();
        context.AuditLog.Add(new Infrastructure.Persistence.AuditLogEntry
        {
            Action = "Created",
            EntityType = "Booking",
            EntityId = Guid.CreateVersion7().ToString(),
            UserId = "test",
            Timestamp = DateTimeOffset.UtcNow,
            Changes = """{"Status":"Confirmed"}""",
        });
        await context.SaveChangesAsync(ct);

        var error = await Should.ThrowAsync<PostgresException>(() =>
            context.Database.ExecuteSqlAsync($"""UPDATE "AuditLog" SET "UserId" = 'tampered'""", ct));

        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Theory]
    [InlineData("UPDATE")]
    [InlineData("DELETE")]
    [InlineData("TRUNCATE")]
    public async Task Audit_log_is_append_only_even_for_the_table_owner(string operation)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = database.CreateMigratorContext();
        await context.Database.ExecuteSqlAsync($"""
            INSERT INTO "AuditLog" ("Action", "EntityType", "EntityId", "Timestamp") VALUES ('Created', 'Booking', 'owner-test', now())
            """, ct);
        FormattableString statement = operation switch
        {
            "UPDATE" => $"""UPDATE "AuditLog" SET "UserId" = 'tampered'""",
            "DELETE" => $"""DELETE FROM "AuditLog" """,
            _ => $"""TRUNCATE "AuditLog" """,
        };

        var error = await Should.ThrowAsync<PostgresException>(() => context.Database.ExecuteSqlAsync(statement, ct));

        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
        error.MessageText.ShouldContain("append-only");
    }

    [Theory]
    [InlineData("UPDATE")]
    [InlineData("DELETE")]
    [InlineData("TRUNCATE")]
    public async Task Event_store_is_append_only_even_for_the_table_owner(string operation)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = database.CreateMigratorContext();
        // Rolled back at the end: the row could never be deleted from the shared database otherwise.
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        var streamId = $"owner-test-{Guid.CreateVersion7()}";
        await context.Database.ExecuteSqlAsync($$"""
            INSERT INTO "BookingEvents" ("StreamId", "StreamVersion", "EventId", "EventType", "EventVersion", "Data", "Metadata", "OccurredAt")
            VALUES ({{streamId}}, 1, gen_random_uuid(), 'BookingCancelled', 1, '{}'::jsonb, '{}'::jsonb, now())
            """, ct);
        FormattableString statement = operation switch
        {
            "UPDATE" => $"""UPDATE "BookingEvents" SET "EventType" = 'Tampered' WHERE "StreamId" = {streamId}""",
            "DELETE" => $"""DELETE FROM "BookingEvents" WHERE "StreamId" = {streamId}""",
            _ => $"""TRUNCATE "BookingEvents" """,
        };

        var error = await Should.ThrowAsync<PostgresException>(() => context.Database.ExecuteSqlAsync(statement, ct));

        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
        error.MessageText.ShouldContain("append-only");
        await transaction.RollbackAsync(ct);
    }

    [Fact]
    public async Task Booking_app_may_only_use_the_event_store_sequence()
    {
        await using var context = database.CreateMigratorContext();

        var privileges = await context.Database.SqlQuery<string>($"""
            SELECT p AS "Value" FROM unnest(ARRAY['USAGE', 'SELECT', 'UPDATE']) AS p
            WHERE has_sequence_privilege('booking_app', '"BookingEvents_GlobalPosition_seq"', p)
            """).ToListAsync(TestContext.Current.CancellationToken);

        privileges.ShouldBe(["USAGE"]);
    }
}
