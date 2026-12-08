using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using Microsoft.EntityFrameworkCore;
using Notification.Worker.Infrastructure.Persistence;
using Npgsql;
using RabbitMQ.Client;
using Testcontainers.PostgreSql;

namespace Notification.IntegrationTests;

/// <summary>
/// PostgreSQL 18, RabbitMQ 4 and Mailpit as compose runs them: the same images, <c>db/init</c> script,
/// <c>deploy/rabbitmq/start.sh</c> definitions and least-privilege users. Migrations run as
/// <c>notification_migrator</c>; the worker connects as <c>notification_app</c> and <c>notification</c>.
/// </summary>
public sealed class NotificationFixture : IAsyncLifetime
{
    public const string AdminPassword = "test-only-admin";
    public const string BookingPassword = "test-only-booking";
    public const string NotificationBrokerPassword = "test-only-notification";
    private const string MigratorPassword = "test-only-migrator";
    private const string AppPassword = "test-only-app";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.7-alpine")
        .WithUsername("postgres")
        .WithPassword("test-only-postgres")
        .WithDatabase("postgres")
        .WithEnvironment("NOTIFICATION_MIGRATOR_PASSWORD", MigratorPassword)
        .WithEnvironment("NOTIFICATION_DB_PASSWORD", AppPassword)
        .WithResourceMapping(Repository("db", "init", "02-create-notification-database.sh"),
            FilePath.Of("/docker-entrypoint-initdb.d/02-create-notification-database.sh"), 0, 0, Unix.FileMode755)
        .Build();

    private readonly IContainer _rabbitMq = new ContainerBuilder("rabbitmq:4.4.1-management-alpine")
        .WithCreateParameterModifier(parameters => parameters.User = "100:101")
        .WithHostname("rabbitmq")
        .WithEntrypoint("sh", "/opt/grand-hotel/start.sh")
        .WithEnvironment("RABBITMQ_ADMIN_PASSWORD", AdminPassword)
        .WithEnvironment("RABBITMQ_BOOKING_PASSWORD", BookingPassword)
        .WithEnvironment("RABBITMQ_NOTIFICATION_PASSWORD", NotificationBrokerPassword)
        .WithEnvironment("RABBITMQ_PRICING_PASSWORD", "test-only-pricing")
        .WithEnvironment("RABBITMQ_ANALYTICS_PASSWORD", "test-only-analytics")
        .WithEnvironment("RABBITMQ_LOYALTY_PASSWORD", "test-only-loyalty")
        .WithResourceMapping(Repository("deploy", "rabbitmq", "start.sh"), FilePath.Of("/opt/grand-hotel/start.sh"), 0, 0, Unix.FileMode644)
        .WithResourceMapping(Repository("deploy", "rabbitmq", "rabbitmq.conf"), FilePath.Of("/etc/rabbitmq/rabbitmq.conf"), 0, 0, Unix.FileMode644)
        .WithTmpfsMount("/run/rabbitmq")
        .WithPortBinding(5672, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server startup complete"))
        .Build();

    private readonly IContainer _mailpit = new ContainerBuilder("axllent/mailpit:v1.34.1")
        .WithEnvironment("MP_SMTP_DISABLE_RDNS", "true")
        .WithEnvironment("MP_DISABLE_VERSION_CHECK", "true")
        .WithPortBinding(1025, assignRandomHostPort: true)
        .WithPortBinding(8025, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(8025).ForPath("/readyz")))
        .Build();

    public string AppConnectionString => ConnectionString("notification_app", AppPassword);

    public string MigratorConnectionString => ConnectionString("notification_migrator", MigratorPassword);

    public string BrokerHost => _rabbitMq.Hostname;

    public int BrokerPort => _rabbitMq.GetMappedPublicPort(5672);

    public string SmtpHost => _mailpit.Hostname;

    public int SmtpPort => _mailpit.GetMappedPublicPort(1025);

    public Uri MailpitApi => new($"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(8025)}/api/v1/");

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _rabbitMq.StartAsync(), _mailpit.StartAsync());
        await using var context = CreateMigratorContext();
        await context.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _postgres.DisposeAsync();
        await _rabbitMq.DisposeAsync();
        await _mailpit.DisposeAsync();
    }

    public NotificationDbContext CreateAppContext() => new(new DbContextOptionsBuilder<NotificationDbContext>().UseNpgsql(AppConnectionString).Options);

    public NotificationDbContext CreateMigratorContext() => new(new DbContextOptionsBuilder<NotificationDbContext>().UseNpgsql(MigratorConnectionString).Options);

    /// <summary>Runs SQL as the container superuser (test set-up only).</summary>
    public async Task ExecuteAsSuperuserAsync(string sql, string database = "postgres")
    {
        var builder = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database };
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public string ConnectionString(string username, string password, string database = "notification") =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database, Username = username, Password = password }.ConnectionString;

    public Task<IConnection> ConnectAsync(string user, string password, CancellationToken cancellationToken) =>
        new ConnectionFactory { HostName = BrokerHost, Port = BrokerPort, VirtualHost = "/hotel", UserName = user, Password = password }
            .CreateConnectionAsync(cancellationToken);

    /// <summary>Mailpit messages whose text contains <paramref name="query"/>.</summary>
    public async Task<JsonElement> SearchMailAsync(string query, CancellationToken cancellationToken)
    {
        using var http = new HttpClient { BaseAddress = MailpitApi };
        return await http.GetFromJsonAsync<JsonElement>(new Uri($"search?query={Uri.EscapeDataString(query)}", UriKind.Relative), cancellationToken);
    }

    public async Task<JsonElement> ReadMailAsync(string id, CancellationToken cancellationToken)
    {
        using var http = new HttpClient { BaseAddress = MailpitApi };
        return await http.GetFromJsonAsync<JsonElement>(new Uri($"message/{id}", UriKind.Relative), cancellationToken);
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
public sealed class NotificationTestGroup : ICollectionFixture<NotificationFixture>
{
    public const string Name = "Notification";
}
