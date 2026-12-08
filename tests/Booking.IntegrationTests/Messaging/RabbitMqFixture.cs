using Booking.IntegrationTests.Persistence;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using RabbitMQ.Client;

namespace Booking.IntegrationTests.Messaging;

/// <summary>
/// RabbitMQ as compose runs it (F-52): the same image, user, <c>deploy/rabbitmq/start.sh</c> and <c>rabbitmq.conf</c>,
/// so vhost <c>/hotel</c> and the least-privilege <c>booking</c> user come from the committed definitions.
/// </summary>
public sealed class RabbitMqFixture : IAsyncLifetime
{
    public const string Image = "rabbitmq:4.4.1-management-alpine";
    public const string VirtualHost = "/hotel";
    public const string BookingUser = "booking";
    public const string BookingPassword = "test-only-booking";
    public const string AdminPassword = "test-only-admin";

    private const int AmqpPort = 5672;

    private readonly IContainer _container = new ContainerBuilder(Image)
        .WithCreateParameterModifier(parameters => parameters.User = "100:101")
        .WithHostname("rabbitmq")
        .WithEntrypoint("sh", "/opt/grand-hotel/start.sh")
        .WithEnvironment("RABBITMQ_ADMIN_PASSWORD", AdminPassword)
        .WithEnvironment("RABBITMQ_BOOKING_PASSWORD", BookingPassword)
        .WithEnvironment("RABBITMQ_NOTIFICATION_PASSWORD", "test-only-notification")
        .WithEnvironment("RABBITMQ_PRICING_PASSWORD", "test-only-pricing")
        .WithEnvironment("RABBITMQ_ANALYTICS_PASSWORD", "test-only-analytics")
        .WithEnvironment("RABBITMQ_LOYALTY_PASSWORD", "test-only-loyalty")
        .WithResourceMapping(Deploy("start.sh"), FilePath.Of("/opt/grand-hotel/start.sh"), 0, 0, Unix.FileMode644)
        .WithResourceMapping(Deploy("rabbitmq.conf"), FilePath.Of("/etc/rabbitmq/rabbitmq.conf"), 0, 0, Unix.FileMode644)
        .WithTmpfsMount("/run/rabbitmq")
        .WithPortBinding(AmqpPort, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server startup complete"))
        .Build();

    public string Host => _container.Hostname;

    public int Port => _container.GetMappedPublicPort(AmqpPort);

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    /// <summary>A connection as <paramref name="user"/>; the tests read the exchange as admin (the booking user reads nothing).</summary>
    public Task<IConnection> ConnectAsync(string user, string password, CancellationToken cancellationToken) =>
        new ConnectionFactory { HostName = Host, Port = Port, VirtualHost = VirtualHost, UserName = user, Password = password }
            .CreateConnectionAsync(cancellationToken);

    public Task<IConnection> ConnectAsAdminAsync(CancellationToken cancellationToken) => ConnectAsync("admin", AdminPassword, cancellationToken);

    private static byte[] Deploy(string file) => File.ReadAllBytes(Path.Combine(PostgresFixture.RepositoryRoot(), "deploy", "rabbitmq", file));
}
