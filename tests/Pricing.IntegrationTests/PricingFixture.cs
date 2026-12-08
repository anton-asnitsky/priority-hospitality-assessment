using System.Text.Json;
using Booking.Contracts;
using BuildingBlocks.Messaging;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Pricing.Api.Infrastructure.Persistence;
using RabbitMQ.Client;
using Testcontainers.PostgreSql;

namespace Pricing.IntegrationTests;

/// <summary>
/// PostgreSQL 18 and RabbitMQ 4 as compose runs them: the same images, <c>db/init/03</c> script and
/// <c>deploy/rabbitmq/start.sh</c> users. Migrations run as <c>pricing_migrator</c>; the API connects as
/// <c>pricing_app</c> and broker user <c>pricing</c>.
/// </summary>
public sealed class PricingFixture : IAsyncLifetime
{
    public const string BookingPassword = "test-only-booking";
    public const string PricingBrokerPassword = "test-only-pricing";
    public const string LoyaltyBrokerPassword = "test-only-loyalty";
    private const string MigratorPassword = "test-only-migrator";
    private const string AppPassword = "test-only-app";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.7-alpine")
        .WithUsername("postgres")
        .WithPassword("test-only-postgres")
        .WithDatabase("postgres")
        .WithEnvironment("PRICING_MIGRATOR_PASSWORD", MigratorPassword)
        .WithEnvironment("PRICING_DB_PASSWORD", AppPassword)
        .WithResourceMapping(Repository("db", "init", "03-create-pricing-database.sh"),
            FilePath.Of("/docker-entrypoint-initdb.d/03-create-pricing-database.sh"), 0, 0, Unix.FileMode755)
        .Build();

    private readonly IContainer _rabbitMq = new ContainerBuilder("rabbitmq:4.4.1-management-alpine")
        .WithCreateParameterModifier(parameters => parameters.User = "100:101")
        .WithHostname("rabbitmq")
        .WithEntrypoint("sh", "/opt/grand-hotel/start.sh")
        .WithEnvironment("RABBITMQ_ADMIN_PASSWORD", "test-only-admin")
        .WithEnvironment("RABBITMQ_BOOKING_PASSWORD", BookingPassword)
        .WithEnvironment("RABBITMQ_NOTIFICATION_PASSWORD", "test-only-notification")
        .WithEnvironment("RABBITMQ_PRICING_PASSWORD", PricingBrokerPassword)
        .WithEnvironment("RABBITMQ_ANALYTICS_PASSWORD", "test-only-analytics")
        .WithEnvironment("RABBITMQ_LOYALTY_PASSWORD", LoyaltyBrokerPassword)
        .WithResourceMapping(Repository("deploy", "rabbitmq", "start.sh"), FilePath.Of("/opt/grand-hotel/start.sh"), 0, 0, Unix.FileMode644)
        .WithResourceMapping(Repository("deploy", "rabbitmq", "rabbitmq.conf"), FilePath.Of("/etc/rabbitmq/rabbitmq.conf"), 0, 0, Unix.FileMode644)
        .WithTmpfsMount("/run/rabbitmq")
        .WithPortBinding(5672, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server startup complete"))
        .Build();

    public string AppConnectionString => ConnectionString("pricing_app", AppPassword);

    public string MigratorConnectionString => ConnectionString("pricing_migrator", MigratorPassword);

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

    public PricingDbContext CreateAppContext() => new(new DbContextOptionsBuilder<PricingDbContext>().UseNpgsql(AppConnectionString).Options);

    public PricingDbContext CreateMigratorContext() => new(new DbContextOptionsBuilder<PricingDbContext>().UseNpgsql(MigratorConnectionString).Options);

    /// <summary>Runs SQL as the container superuser (test set-up only).</summary>
    public async Task ExecuteAsSuperuserAsync(string sql, string database = "pricing")
    {
        var builder = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database };
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public string ConnectionString(string username, string password, string database = "pricing") =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database, Username = username, Password = password }.ConnectionString;

    public Task<IConnection> ConnectAsync(string user, string password, CancellationToken cancellationToken) =>
        new ConnectionFactory { HostName = BrokerHost, Port = BrokerPort, VirtualHost = "/hotel", UserName = user, Password = password }
            .CreateConnectionAsync(cancellationToken);

    /// <summary>Publishes as booking-api does: the booking user, booking.events, persistent, confirmed.</summary>
    public Task PublishAsync(string routingKey, string eventType, Guid bookingId, int streamVersion, object data, CancellationToken cancellationToken) =>
        PublishAsync("booking", BookingPassword, BookingEvents.Exchange, routingKey, eventType, BookingEvents.Producer,
            BookingEvents.StreamId(bookingId), streamVersion, data, cancellationToken);

    /// <summary>F-71: a tier change as loyalty-api relays it (the loyalty user, loyalty.events, stream member-{guestId}).</summary>
    public Task PublishTierChangedAsync(Guid guestId, string? tier, int streamVersion, CancellationToken cancellationToken) =>
        PublishAsync("loyalty", LoyaltyBrokerPassword, LoyaltyEvents.Exchange, LoyaltyEvents.TierChangedRoutingKey, LoyaltyEvents.TierChanged,
            LoyaltyEvents.Producer, LoyaltyEvents.StreamId(guestId), streamVersion,
            new { guestId, previousTier = (string?)null, tier, pointsBalance = 12_000, effectiveAt = DateTimeOffset.UtcNow }, cancellationToken);

    /// <summary>F-62: booking-api's erasure event (booking.events, stream guest-{guestId}).</summary>
    public Task PublishGuestErasedAsync(Guid guestId, CancellationToken cancellationToken) =>
        PublishAsync("booking", BookingPassword, BookingEvents.Exchange, BookingEvents.GuestErasedRoutingKey, BookingEvents.GuestErased,
            BookingEvents.Producer, $"guest-{guestId}", 1,
            new { guestId, erasedAt = DateTimeOffset.UtcNow, requestedByRole = "Admin", legalHoldRetained = Array.Empty<string>() }, cancellationToken);

    private async Task PublishAsync(
        string user, string password, string exchange, string routingKey, string eventType, string producer, string streamId, int streamVersion,
        object data, CancellationToken cancellationToken)
    {
        var eventId = Guid.CreateVersion7();
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new EventEnvelope(eventId, eventType, 1, DateTimeOffset.UtcNow, "it-correlation", null, producer,
                streamId, streamVersion, JsonSerializer.SerializeToElement(data, data.GetType(), JsonSerializerOptions.Web)),
            JsonSerializerOptions.Web);
        await using var connection = await ConnectAsync(user, password, cancellationToken);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), cancellationToken);
        var properties = new BasicProperties
        {
            MessageId = eventId.ToString(),
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            Headers = new Dictionary<string, object?> { [MessageHeaders.CorrelationId] = "it-correlation" },
        };
        await channel.BasicPublishAsync(exchange, routingKey, mandatory: true, properties, body, cancellationToken);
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
public sealed class PricingTestGroup : ICollectionFixture<PricingFixture>
{
    public const string Name = "Pricing";
}
