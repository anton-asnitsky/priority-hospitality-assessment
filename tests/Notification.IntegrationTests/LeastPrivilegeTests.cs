using Booking.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Notification.Worker.Infrastructure.Persistence;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Notification.IntegrationTests;

/// <summary>
/// Least privilege of notification-worker (T-38, ADR 0018): its broker user owns only <c>notification.*</c> and can
/// only read booking.events; its database role has exactly the grants of the migrations; the committed SQL script
/// builds the same schema; the inbox clean-up deletes only expired rows.
/// </summary>
[Collection(NotificationTestGroup.Name)]
public sealed class LeastPrivilegeTests(NotificationFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Broker_user_cannot_publish_booking_events()
    {
        await using var connection = await fixture.ConnectAsync("notification", NotificationFixture.NotificationBrokerPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), Ct);

        var error = await Should.ThrowAsync<Exception>(() =>
            channel.BasicPublishAsync(BookingEvents.Exchange, BookingEvents.CreatedRoutingKey, "{}"u8.ToArray(), Ct).AsTask());

        error.ShouldBeAssignableTo<OperationInterruptedException>();
        error.Message.ShouldContain("ACCESS_REFUSED");
    }

    [Theory]
    [InlineData("booking.realtime-push")]
    [InlineData("analytics.booking-created.v1")]
    public async Task Broker_user_cannot_declare_queues_of_other_services(string queue)
    {
        await using var connection = await fixture.ConnectAsync("notification", NotificationFixture.NotificationBrokerPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);

        var error = await Should.ThrowAsync<OperationInterruptedException>(() => channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: Ct));

        error.Message.ShouldContain("ACCESS_REFUSED");
    }

    [Fact]
    public async Task Database_role_has_exactly_the_grants_of_the_migrations()
    {
        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT table_name || ':' || string_agg(privilege_type, ',' ORDER BY privilege_type)
            FROM information_schema.role_table_grants
            WHERE grantee = 'notification_app' AND table_schema = 'public'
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

        grants.ShouldBe(["Notifications:DELETE,INSERT,SELECT", "ProcessedMessages:DELETE,INSERT,SELECT"]);
    }

    [Fact]
    public async Task Committed_sql_script_builds_the_same_schema_and_is_idempotent()
    {
        await fixture.ExecuteAsSuperuserAsync("DROP DATABASE IF EXISTS notification_script");
        await fixture.ExecuteAsSuperuserAsync("CREATE DATABASE notification_script OWNER notification_migrator");
        await fixture.ExecuteAsSuperuserAsync("REVOKE ALL ON SCHEMA public FROM PUBLIC; ALTER SCHEMA public OWNER TO notification_migrator", "notification_script");
        var script = await File.ReadAllTextAsync(Path.Combine(NotificationFixture.RepositoryRoot(), "db", "scripts", "notification.sql"), Ct);
        var scripted = ConnectionString("notification_script");

        await ExecuteAsync(scripted, script);
        var first = await SchemaAsync(scripted);
        await ExecuteAsync(scripted, script);

        first.ShouldContain("options ProcessedMessages autovacuum_vacuum_scale_factor=0.05");
        (await SchemaAsync(scripted)).ShouldBe(first);
        first.ShouldBe(await SchemaAsync(fixture.MigratorConnectionString));
    }

    [Fact]
    public async Task Inbox_cleanup_deletes_only_rows_older_than_30_days()
    {
        var old = Guid.CreateVersion7();
        var recent = Guid.CreateVersion7();
        await using (var db = fixture.CreateAppContext())
        {
            db.ProcessedMessages.AddRange(
                new ProcessedMessage { EventId = old, Consumer = "notification", ProcessedAt = DateTimeOffset.UtcNow.AddDays(-31) },
                new ProcessedMessage { EventId = recent, Consumer = "notification", ProcessedAt = DateTimeOffset.UtcNow.AddDays(-29) });
            await db.SaveChangesAsync(Ct);
        }

        var services = new ServiceCollection()
            .AddDbContext<NotificationDbContext>(options => options.UseNpgsql(fixture.AppConnectionString))
            .BuildServiceProvider();
        await using (services)
        {
            var cleanup = new InboxCleanup(
                services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<InboxCleanup>.Instance);
            (await cleanup.PurgeAsync(Ct)).ShouldBeGreaterThanOrEqualTo(1);
        }

        await using var check = fixture.CreateAppContext();
        (await check.ProcessedMessages.AnyAsync(m => m.EventId == old, Ct)).ShouldBeFalse();
        (await check.ProcessedMessages.AnyAsync(m => m.EventId == recent, Ct)).ShouldBeTrue();
    }

    private string ConnectionString(string database) =>
        new NpgsqlConnectionStringBuilder(fixture.MigratorConnectionString) { Database = database }.ConnectionString;

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>Tables, columns, constraints, indexes and grants of schema public, as comparable lines.</summary>
    private static async Task<List<string>> SchemaAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT 'column ' || table_name || '.' || column_name || ' ' || data_type || ' ' || is_nullable
            FROM information_schema.columns WHERE table_schema = 'public'
            UNION ALL
            SELECT 'constraint ' || conrelid::regclass || ' ' || conname || ' ' || pg_get_constraintdef(oid)
            FROM pg_constraint WHERE connamespace = 'public'::regnamespace
            UNION ALL
            SELECT 'index ' || indexname || ' ' || indexdef FROM pg_indexes WHERE schemaname = 'public'
            UNION ALL
            SELECT 'options ' || relname || ' ' || array_to_string(reloptions, ',')
            FROM pg_class WHERE relnamespace = 'public'::regnamespace AND reloptions IS NOT NULL
            UNION ALL
            SELECT 'grant ' || table_name || ' ' || grantee || ' ' || privilege_type
            FROM information_schema.role_table_grants WHERE table_schema = 'public' AND grantee = 'notification_app'
            ORDER BY 1
            """,
            connection);
        var lines = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }
}
