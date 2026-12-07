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

    [Theory]
    [InlineData("TRUNCATE")]
    [InlineData("REFERENCES")]
    [InlineData("TRIGGER")]
    public async Task Booking_app_has_no_structural_privilege_on_any_table(string privilege)
    {
        await using var context = database.CreateAppContext();

        var tables = await context.Database.SqlQuery<string>($"""
            SELECT c.relname AS "Value" FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relkind = 'r' AND has_table_privilege('booking_app', c.oid, {privilege})
            """).ToListAsync(TestContext.Current.CancellationToken);

        tables.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("booking_app", true)]
    [InlineData("public", false)]
    public async Task Only_booking_app_may_execute_available_rooms(string role, bool expected)
    {
        await using var context = database.CreateMigratorContext();

        // Grantee 0 is PUBLIC: its default EXECUTE grant was revoked (ADR 0018 rule 6).
        var granted = await context.Database
            .SqlQuery<bool>($"""
                SELECT EXISTS (
                    SELECT 1 FROM pg_proc p, aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
                    WHERE p.oid = 'public.available_rooms(integer, date, date)'::regprocedure
                      AND a.privilege_type = 'EXECUTE'
                      AND a.grantee = CASE WHEN {role} = 'public' THEN 0::oid ELSE (SELECT oid FROM pg_roles WHERE rolname = {role}) END
                ) AS "Value"
                """)
            .SingleAsync(TestContext.Current.CancellationToken);

        granted.ShouldBe(expected);
    }

    [Fact]
    public async Task Available_rooms_runs_with_the_callers_rights()
    {
        await using var context = database.CreateMigratorContext();

        var definer = await context.Database
            .SqlQuery<bool>($"""SELECT prosecdef AS "Value" FROM pg_proc WHERE oid = 'public.available_rooms(integer, date, date)'::regprocedure""")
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
}
