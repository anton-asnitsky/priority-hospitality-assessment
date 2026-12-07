using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace Booking.IntegrationTests.Rooms;

/// <summary>
/// Redis as compose runs it (F-51): the default user off, one ACL user limited to the <c>avail:*</c> keys (plus read
/// access to HybridCache's global tag key) and to non-dangerous data commands and INFO, no persistence, LRU eviction.
/// </summary>
public sealed class RedisFixture : IAsyncLifetime
{
    public const string User = "booking";
    public const string Image = "redis:8.12-alpine";
    public const string Password = "test-only-redis";
    public const string PasswordPlaceholder = "<password>";

    private const int Port = 6379;

    // Generic container: the module's readiness probe pings as the default user, which is off here.
    private readonly IContainer _container = new ContainerBuilder("redis:8-alpine")
        .WithPortBinding(Port, assignRandomHostPort: true)
        // Plus a test-only admin to read the ACL log; compose has no such user.
        .WithCommand(["redis-server", .. Arguments, "--user", "inspector", "on", ">test-only-inspector", "~*", "&*", "+@all"])
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Ready to accept connections"))
        .Build();

    /// <summary>The same server arguments as compose.yaml (kept in sync by <c>RedisComposeTests</c>).</summary>
    public static string[] Arguments =>
    [
        "--save", "", "--appendonly", "no", "--maxmemory", "96mb", "--maxmemory-policy", "allkeys-lru",
        "--user", "default", "off",
        "--user", User, "on", $">{Password}", "~avail:*", "%R~__MSFT_HCT__*", "resetchannels", "-@all", "+@read", "+@write", "+@connection", "-@dangerous", "+info",
    ];

    public string ConnectionString => $"{_container.Hostname}:{_container.GetMappedPublicPort(Port)},user={User},password={Password}";

    public Task PauseAsync(CancellationToken cancellationToken) => _container.PauseAsync(cancellationToken);

    public Task UnpauseAsync(CancellationToken cancellationToken) => _container.UnpauseAsync(cancellationToken);

    public async Task<string> ExecAsync(params string[] command)
    {
        var result = await _container.ExecAsync(["redis-cli", "--user", User, "--pass", Password, "--no-auth-warning", .. command]);
        return result.Stdout.Trim();
    }

    /// <summary>Denied commands of the ACL user (<c>ACL LOG</c>), read as the inspector.</summary>
    public async Task<string> AclLogAsync()
    {
        var result = await _container.ExecAsync(["redis-cli", "--user", "inspector", "--pass", "test-only-inspector", "--no-auth-warning", "ACL", "LOG"]);
        return result.Stdout.Trim();
    }

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}
