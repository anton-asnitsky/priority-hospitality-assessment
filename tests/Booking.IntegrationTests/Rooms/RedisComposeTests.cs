using Booking.IntegrationTests.Persistence;

namespace Booking.IntegrationTests.Rooms;

/// <summary>The Redis the cache tests run against is the one compose starts (same image, same ACL and limits).</summary>
public class RedisComposeTests
{
    [Fact]
    public void Compose_redis_matches_the_tested_server_arguments()
    {
        var lines = File.ReadAllLines(Path.Combine(PostgresFixture.RepositoryRoot(), "compose.yaml"));
        var service = Array.IndexOf(lines, "  redis:");
        service.ShouldBeGreaterThan(0);
        var block = lines.Skip(service + 1).TakeWhile(line => line.Length == 0 || line.StartsWith("   ", StringComparison.Ordinal)).ToList();
        var command = block.SkipWhile(line => line.Trim() != "command:").Skip(1)
            .TakeWhile(line => line.StartsWith("      - ", StringComparison.Ordinal))
            .Select(line => line.Trim()[2..].Trim('"'))
            .ToList();

        block.ShouldContain($"    image: {RedisFixture.Image}");
        command[0].ShouldBe("redis-server");
        command.Skip(1).Select(argument => argument.Replace("${REDIS_PASSWORD:-dev-only-redis}", RedisFixture.PasswordPlaceholder, StringComparison.Ordinal))
            .ShouldBe(RedisFixture.Arguments.Select(argument => argument.Replace(RedisFixture.Password, RedisFixture.PasswordPlaceholder, StringComparison.Ordinal)));
    }
}
