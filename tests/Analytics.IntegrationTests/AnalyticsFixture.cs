using System.Text.Json;
using Analytics.Api.Infrastructure.Persistence;
using Booking.Contracts;
using BuildingBlocks.Messaging;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using RabbitMQ.Client;
using Testcontainers.PostgreSql;

namespace Analytics.IntegrationTests;

/// <summary>
/// PostgreSQL 18 and RabbitMQ 4 as compose runs them: the same images, <c>db/init/04</c> script and
/// <c>deploy/rabbitmq/start.sh</c> users. Migrations run as <c>analytics_migrator</c>; the API connects as
/// <c>analytics_app</c> and broker user <c>analytics</c>.
/// </summary>
public sealed class AnalyticsFixture : IAsyncLifetime
{
    public const string BookingPassword = "test-only-booking";
    public const string AnalyticsBrokerPassword = "test-only-analytics";
    private const string MigratorPassword = "test-only-migrator";
    private const string AppPassword = "test-only-app";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.7-alpine")
        .WithUsername("postgres")
        .WithPassword("test-only-postgres")
        .WithDatabase("postgres")
        .WithEnvironment("ANALYTICS_MIGRATOR_PASSWORD", MigratorPassword)
        .WithEnvironment("ANALYTICS_DB_PASSWORD", AppPassword)
        .WithResourceMapping(Repository("db", "init", "04-create-analytics-database.sh"),
            FilePath.Of("/docker-entrypoint-initdb.d/04-create-analytics-database.sh"), 0, 0, Unix.FileMode755)
        .Build();

    private readonly IContainer _rabbitMq = new ContainerBuilder("rabbitmq:4.4.1-management-alpine")
        .WithCreateParameterModifier(parameters => parameters.User = "100:101")
        .WithHostname("rabbitmq")
        .WithEntrypoint("sh", "/opt/grand-hotel/start.sh")
        .WithEnvironment("RABBITMQ_ADMIN_PASSWORD", "test-only-admin")
        .WithEnvironment("RABBITMQ_BOOKING_PASSWORD", BookingPassword)
        .WithEnvironment("RABBITMQ_NOTIFICATION_PASSWORD", "test-only-notification")
        .WithEnvironment("RABBITMQ_PRICING_PASSWORD", "test-only-pricing")
        .WithEnvironment("RABBITMQ_ANALYTICS_PASSWORD", AnalyticsBrokerPassword)
        .WithEnvironment("RABBITMQ_LOYALTY_PASSWORD", "test-only-loyalty")
        .WithResourceMapping(Repository("deploy", "rabbitmq", "start.sh"), FilePath.Of("/opt/grand-hotel/start.sh"), 0, 0, Unix.FileMode644)
        .WithResourceMapping(Repository("deploy", "rabbitmq", "rabbitmq.conf"), FilePath.Of("/etc/rabbitmq/rabbitmq.conf"), 0, 0, Unix.FileMode644)
        .WithTmpfsMount("/run/rabbitmq")
        .WithPortBinding(5672, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server startup complete"))
        .Build();

    public string AppConnectionString => ConnectionString("analytics_app", AppPassword);

    public string MigratorConnectionString => ConnectionString("analytics_migrator", MigratorPassword);

    public string BrokerHost => _rabbitMq.Hostname;

    public int BrokerPort => _rabbitMq.GetMappedPublicPort(5672);

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _rabbitMq.StartAsync());
        await using var context = CreateMigratorContext();
        await context.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _postgres.DisposeAsync();
        await _rabbitMq.DisposeAsync();
    }

    public AnalyticsDbContext CreateAppContext() => new(new DbContextOptionsBuilder<AnalyticsDbContext>().UseNpgsql(AppConnectionString).Options);

    public AnalyticsDbContext CreateMigratorContext() => new(new DbContextOptionsBuilder<AnalyticsDbContext>().UseNpgsql(MigratorConnectionString).Options);

    /// <summary>Runs SQL as the container superuser (test set-up only).</summary>
    public async Task ExecuteAsSuperuserAsync(string sql, string database = "analytics")
    {
        var builder = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database };
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Runs <c>04-create-analytics-database.sh</c> again inside the container, as compose's
    /// <c>analytics-db-init</c> does on every <c>up</c>.</summary>
    public async Task RerunInitScriptAsync(CancellationToken cancellationToken)
    {
        var result = await _postgres.ExecAsync(
            ["env", "POSTGRES_USER=postgres", "sh", "/docker-entrypoint-initdb.d/04-create-analytics-database.sh"], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"The init script failed ({result.ExitCode}): {result.Stderr}");
        }
    }

    public string ConnectionString(string username, string password, string database = "analytics") =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database, Username = username, Password = password }.ConnectionString;

    public Task<IConnection> ConnectAsync(string user, string password, CancellationToken cancellationToken) =>
        new ConnectionFactory { HostName = BrokerHost, Port = BrokerPort, VirtualHost = "/hotel", UserName = user, Password = password }
            .CreateConnectionAsync(cancellationToken);

    /// <summary>Publishes as booking-api does: the booking user, booking.events, persistent, confirmed.</summary>
    public async Task PublishAsync(
        string routingKey, string eventType, Guid bookingId, int streamVersion, object data, CancellationToken cancellationToken, DateTimeOffset? occurredAt = null)
    {
        var eventId = Guid.CreateVersion7();
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new EventEnvelope(eventId, eventType, 1, occurredAt ?? DateTimeOffset.UtcNow, "it-correlation", null, BookingEvents.Producer,
                BookingEvents.StreamId(bookingId), streamVersion, JsonSerializer.SerializeToElement(data, data.GetType(), JsonSerializerOptions.Web)),
            JsonSerializerOptions.Web);
        await using var connection = await ConnectAsync("booking", BookingPassword, cancellationToken);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), cancellationToken);
        var properties = new BasicProperties
        {
            MessageId = eventId.ToString(),
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            Headers = new Dictionary<string, object?> { [MessageHeaders.CorrelationId] = "it-correlation" },
        };
        await channel.BasicPublishAsync(BookingEvents.Exchange, routingKey, mandatory: true, properties, body, cancellationToken);
    }

    public static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Booking.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root (Booking.slnx) not found.");
    }

    private static byte[] Repository(params string[] path) => File.ReadAllBytes(Path.Combine([RepositoryRoot(), .. path]));
}

[CollectionDefinition(Name)]
public sealed class AnalyticsTestGroup : ICollectionFixture<AnalyticsFixture>
{
    public const string Name = "Analytics";
}
