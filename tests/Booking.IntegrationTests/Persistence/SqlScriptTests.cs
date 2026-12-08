using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Booking.IntegrationTests.Persistence;

/// <summary>A database created only from <c>db/scripts/booking.sql</c> (F-34).</summary>
public sealed class ScriptedPostgresFixture() : PostgresFixture(useSqlScript: true);

/// <summary>
/// F-34 (S-04): the committed idempotent script builds the same database as EF Core's migrator, can be
/// applied again without changes, and leaves EF Core with nothing to apply. CI also applies it twice
/// with psql in the <c>db</c> job and checks it is current (<c>db/generate-script.sh --check</c>).
/// </summary>
[Collection(PostgresTestGroup.Name)]
public class SqlScriptTests(PostgresFixture migrated, ScriptedPostgresFixture scripted) : IClassFixture<ScriptedPostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Script_builds_the_same_schema_as_the_migrations()
    {
        var expected = await SchemaAsync(migrated);
        var actual = await SchemaAsync(scripted);

        expected.ShouldNotBeEmpty();
        actual.Except(expected).ShouldBeEmpty("only in the scripted database");
        expected.Except(actual).ShouldBeEmpty("only in the migrated database");
    }

    [Fact]
    public async Task Script_records_every_migration_so_EF_Core_has_nothing_to_apply()
    {
        await using var context = scripted.CreateMigratorContext();

        (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        (await context.Database.GetAppliedMigrationsAsync(Ct)).ShouldBe(context.Database.GetMigrations());
    }

    [Fact]
    public async Task Script_applied_again_changes_nothing()
    {
        var before = await SchemaAsync(scripted);

        await scripted.ApplySqlScriptAsync(Ct);

        (await SchemaAsync(scripted)).ShouldBe(before);
        await using var context = scripted.CreateAppContext();
        (await context.Rooms.CountAsync(Ct)).ShouldBe(20);
    }

    [Fact]
    public async Task Runtime_role_can_use_a_scripted_database()
    {
        await using var context = scripted.CreateAppContext();

        (await context.Rooms.CountAsync(Ct)).ShouldBe(20);
        (await context.Guests.AnyAsync(guest => guest.Id == SeedData.DemoGuest1Id, Ct)).ShouldBeTrue();
    }

    /// <summary>
    /// Columns, constraints, indexes, routines, triggers, extensions, the ACLs of schemas, tables, sequences
    /// and routines (REVOKEs included), and the migration history, as
    /// sorted text lines. Seed rows are counted, not compared: tests add bookings to the shared database.
    /// Routine bodies are compared without leading indentation: <c>migrations script --idempotent</c> indents
    /// every statement inside its <c>DO</c> block by four spaces, the dollar-quoted body included.
    /// </summary>
    private static async Task<List<string>> SchemaAsync(PostgresFixture database)
    {
        await using var context = database.CreateMigratorContext();
        return await context.Database.SqlQuery<string>($"""
            SELECT 'column ' || table_name || '.' || column_name || ' ' || data_type || ' ' || is_nullable
                   || ' ' || coalesce(column_default, '') || ' ' || is_identity AS "Value"
            FROM information_schema.columns WHERE table_schema = 'public'
            UNION ALL
            SELECT 'constraint ' || conrelid::regclass::text || ' ' || conname || ' ' || pg_get_constraintdef(oid)
            FROM pg_constraint WHERE connamespace = 'public'::regnamespace
            UNION ALL
            SELECT 'index ' || indexname || ' ' || indexdef FROM pg_indexes WHERE schemaname = 'public'
            UNION ALL
            SELECT 'routine ' || p.oid::regprocedure::text || ' ' || regexp_replace(pg_get_functiondef(p.oid), '\n[ \t]+', E'\n', 'g')
            FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
            UNION ALL
            SELECT 'trigger ' || pg_get_triggerdef(t.oid)
            FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid
            WHERE NOT t.tgisinternal AND c.relnamespace = 'public'::regnamespace
            UNION ALL
            SELECT 'extension ' || extname || ' in ' || extnamespace::regnamespace::text FROM pg_extension
            UNION ALL
            SELECT 'schema acl ' || nspname || ' ' || coalesce(nspacl::text, '') || ' owner ' || nspowner::regrole::text
            FROM pg_namespace WHERE nspname IN ('public', 'extensions')
            UNION ALL
            SELECT 'relation acl ' || relkind::text || ' ' || relname || ' ' || coalesce(relacl::text, '')
            FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relkind IN ('r', 'S', 'v', 'm', 'p')
            UNION ALL
            SELECT 'routine acl ' || oid::regprocedure::text || ' ' || coalesce(proacl::text, '')
            FROM pg_proc WHERE pronamespace = 'public'::regnamespace
            UNION ALL
            SELECT 'migration ' || "MigrationId" FROM "__EFMigrationsHistory"
            UNION ALL
            SELECT 'rooms ' || count(*) FROM "Rooms"
            UNION ALL
            SELECT 'hotels ' || count(*) FROM "Hotels"
            """).OrderBy(line => line).ToListAsync(Ct);
    }
}
