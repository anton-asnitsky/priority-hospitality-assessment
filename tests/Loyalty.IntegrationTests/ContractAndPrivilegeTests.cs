using System.Text.RegularExpressions;
using Booking.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Loyalty.IntegrationTests;

/// <summary>
/// ADR 0019 / D-15: the mapped routes equal <c>docs/api/loyalty-api.yaml</c>. ADR 0018 / T-38: the database role has
/// exactly the grants of the migration (cross-database isolation: <c>db/tests/smoke.sh</c>), and the broker user owns only <c>loyalty.*</c>: it may publish to <c>loyalty.events</c> but not
/// reconfigure it, and never publish booking events. The ledger is append-only for the runtime role.
/// </summary>
[Collection(LoyaltyTestGroup.Name)]
public sealed partial class ContractAndPrivilegeTests(LoyaltyFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Mapped_api_routes_equal_the_contract()
    {
        using var factory = new LoyaltyApiFactory(fixture);
        var mapped = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/", StringComparison.Ordinal))
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"]).Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Order().ToList();

        var yaml = File.ReadAllText(Path.Combine(LoyaltyFixture.RepositoryRoot(), "docs", "api", "loyalty-api.yaml"));
        var described = PathBlock().Matches(yaml).Select(m => $"{m.Groups[2].Value.ToUpperInvariant()} {m.Groups[1].Value}").Order().ToList();

        mapped.ShouldBe(described);
    }

    [Fact]
    public async Task Database_role_has_exactly_the_grants_of_the_migration()
    {
        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT table_name || ':' || string_agg(privilege_type, ',' ORDER BY privilege_type)
            FROM information_schema.role_table_grants
            WHERE grantee = 'loyalty_app' AND table_schema = 'public'
            GROUP BY table_name ORDER BY table_name
            """,
            connection);
        var grants = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                grants.Add(reader.GetString(0));
            }
        }

        grants.ShouldBe(
        [
            "BookingAccruals:INSERT,SELECT,UPDATE",
            "Members:INSERT,SELECT,UPDATE",
            "OutboxMessages:DELETE,INSERT,SELECT,UPDATE",
            "PointsLedger:INSERT,SELECT",
            "TierRules:SELECT",
        ]);
    }

    [Theory]
    [InlineData("CREATE TABLE sneaky (id int)")]
    [InlineData("ALTER TABLE \"Members\" ADD COLUMN x int")]
    [InlineData("DELETE FROM \"PointsLedger\"")]
    [InlineData("UPDATE \"PointsLedger\" SET \"Points\" = 1")]
    [InlineData("TRUNCATE \"PointsLedger\"")]
    [InlineData("UPDATE \"TierRules\" SET \"MinPoints\" = 1")]
    [InlineData("DELETE FROM \"Members\"")]
    [InlineData("SELECT * FROM \"__EFMigrationsHistory\"")]
    public async Task Database_role_cannot_change_the_schema_or_read_the_history(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);

        (await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact]
    public async Task The_init_script_is_idempotent_and_sets_the_role_timeouts()
    {
        // A second run (compose's loyalty-db-init on every up) must succeed and leave the roles as they were.
        await fixture.RerunInitScriptAsync(Ct);
        await fixture.RerunInitScriptAsync(Ct);
        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SHOW statement_timeout", connection);

        (await command.ExecuteScalarAsync(Ct)).ShouldBe("30s");
    }

    [Fact]
    public async Task The_committed_sql_script_builds_the_same_schema_as_the_migrations()
    {
        await fixture.ExecuteAsSuperuserAsync("DROP DATABASE IF EXISTS loyalty_script; CREATE DATABASE loyalty_script OWNER loyalty_migrator", "postgres");
        var script = await File.ReadAllTextAsync(Path.Combine(LoyaltyFixture.RepositoryRoot(), "db", "scripts", "loyalty.sql"), Ct);
        // loyalty_app has no CONNECT on the copy; the grants only need the role to exist.
        await using (var migrator = new NpgsqlConnection(fixture.ConnectionString("loyalty_migrator", "test-only-migrator", "loyalty_script")))
        {
            await migrator.OpenAsync(Ct);
            for (var run = 0; run < 2; run++)
            {
                await using var apply = new NpgsqlCommand(script, migrator);
                await apply.ExecuteNonQueryAsync(Ct);
            }
        }

        (await SchemaAsync("loyalty_script")).ShouldBe(await SchemaAsync("loyalty"));
    }

    [Fact]
    public async Task Broker_user_cannot_publish_booking_events()
    {
        await using var connection = await fixture.ConnectAsync("loyalty", LoyaltyFixture.LoyaltyBrokerPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), Ct);

        var error = await Should.ThrowAsync<Exception>(() =>
            channel.BasicPublishAsync(BookingEvents.Exchange, BookingEvents.CreatedRoutingKey, "{}"u8.ToArray(), Ct).AsTask());

        error.Message.ShouldContain("ACCESS_REFUSED");
    }

    [Theory]
    [InlineData("notification.booking-created.v1")]
    [InlineData("analytics.booking-created.v1")]
    [InlineData("booking.realtime-push")]
    [InlineData("loyalty.anything-else")]
    public async Task Broker_user_cannot_declare_queues_of_other_services(string queue)
    {
        await using var connection = await fixture.ConnectAsync("loyalty", LoyaltyFixture.LoyaltyBrokerPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);

        var error = await Should.ThrowAsync<OperationInterruptedException>(() => channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: Ct));

        error.Message.ShouldContain("ACCESS_REFUSED");
    }

    [Fact]
    public async Task Broker_user_cannot_reconfigure_its_exchange()
    {
        await using var connection = await fixture.ConnectAsync("loyalty", LoyaltyFixture.LoyaltyBrokerPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);

        var error = await Should.ThrowAsync<OperationInterruptedException>(() => channel.ExchangeDeleteAsync(LoyaltyEvents.Exchange, cancellationToken: Ct));

        error.Message.ShouldContain("ACCESS_REFUSED");
    }

    private async Task<List<string>> SchemaAsync(string database)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString("loyalty_migrator", "test-only-migrator", database));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT 'column ' || table_name || '.' || column_name || ' ' || data_type || ' ' || is_nullable
            FROM information_schema.columns WHERE table_schema = 'public' AND table_name <> '__EFMigrationsHistory'
            UNION ALL SELECT 'index ' || indexdef FROM pg_indexes WHERE schemaname = 'public'
            UNION ALL SELECT 'check ' || conname || ' ' || pg_get_constraintdef(oid) FROM pg_constraint WHERE connamespace = 'public'::regnamespace
            UNION ALL SELECT 'grant ' || table_name || ' ' || grantee || ' ' || privilege_type FROM information_schema.role_table_grants
              WHERE table_schema = 'public' AND grantee = 'loyalty_app'
            ORDER BY 1
            """,
            connection);
        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    [GeneratedRegex(@"^  (/[^:\s]+):\r?\n    (get|put|post|delete|patch):", RegexOptions.Multiline)]
    private static partial Regex PathBlock();
}
