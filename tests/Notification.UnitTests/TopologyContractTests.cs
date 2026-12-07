using System.Globalization;
using System.Text.RegularExpressions;
using BuildingBlocks.Messaging;
using Notification.Worker.Infrastructure.Messaging;

namespace Notification.UnitTests;

/// <summary>
/// ADR 0019 fitness function: the queues notification-worker declares are the ones <c>docs/api/asyncapi.yaml</c>
/// describes for consumer <c>notification</c>: names, bindings, arguments, delay tiers and the dead-letter queue.
/// </summary>
public partial class TopologyContractTests
{
    /// <summary>Described in the contract, declared by the features that consume them.</summary>
    private static readonly string[] Later = ["notification.guest-erased.v1", "notification.loyalty-tier-changed.v1"];

    [Fact]
    public void Declared_work_queues_match_the_contract()
    {
        var contract = ContractQueues();
        var topology = NotificationTopology.Create();

        foreach (var queue in topology.Queues)
        {
            contract.ShouldContainKey(queue.Name);
            var described = contract[queue.Name];
            described.Exchange.ShouldBe(queue.Exchange);
            described.RoutingKey.ShouldBe(queue.RoutingKey);
            described.Arguments.ShouldBe(
                topology.WorkQueueArguments().ToDictionary(a => a.Key, a => Convert.ToString(a.Value, CultureInfo.InvariantCulture)!),
                ignoreOrder: true);
        }

        contract.Keys.Except(topology.Queues.Select(q => q.Name)).ShouldBe(Later, ignoreOrder: true);
    }

    [Fact]
    public void Delay_tiers_and_dead_letter_queue_match_the_contract()
    {
        var yaml = Contract();
        var topology = NotificationTopology.Create();

        topology.DelayTiers.Select(t => t.Name).ShouldBe(["10s", "1m", "5m"]);
        topology.DelayTiers.Select(t => (long)t.Ttl.TotalMilliseconds).ShouldBe([10_000L, 60_000L, 300_000L]);
        yaml.ShouldContain("enum: ['10s', '1m', '5m']");
        yaml.ShouldContain("`x-message-ttl` = 10 000, 60 000 or 300 000 ms");
        yaml.ShouldContain($"x-message-ttl: {(long)ConsumerTopology.DeadLetterTtl.TotalMilliseconds}");
        topology.DeadLetterQueue.ShouldBe("notification.dead-letter");
        topology.DeadLetterExchange.ShouldBe("notification.dlx");
        topology.RequeueExchange.ShouldBe("notification.requeue");
    }

    private sealed record DescribedQueue(string Exchange, string RoutingKey, Dictionary<string, string> Arguments);

    /// <summary>Channel blocks whose address is <c>notification.*.v1</c>, read line by line (no YAML library needed).</summary>
    private static Dictionary<string, DescribedQueue> ContractQueues()
    {
        var queues = new Dictionary<string, DescribedQueue>(StringComparer.Ordinal);
        var lines = Contract().ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var address = Address().Match(lines[i]);
            if (!address.Success)
            {
                continue;
            }

            string? exchange = null, routingKey = null;
            var arguments = new Dictionary<string, string>(StringComparer.Ordinal);
            var inArguments = false;
            for (var j = i + 1; j < lines.Length && !ChannelStart().IsMatch(lines[j]); j++)
            {
                var line = lines[j];
                if (line.StartsWith("      - exchange: ", StringComparison.Ordinal))
                {
                    exchange = line["      - exchange: ".Length..].Trim();
                }
                else if (line.StartsWith("        routingKey: ", StringComparison.Ordinal))
                {
                    routingKey = line["        routingKey: ".Length..].Trim();
                }

                if (line == "    x-queue-arguments:")
                {
                    inArguments = true;
                    continue;
                }

                var argument = Argument().Match(line);
                if (inArguments && argument.Success)
                {
                    arguments[argument.Groups[1].Value] = argument.Groups[2].Value.Trim();
                }
                else
                {
                    inArguments = false;
                }
            }

            queues[address.Groups[1].Value] = new DescribedQueue(exchange!, routingKey!, arguments);
        }

        return queues;
    }

    private static string Contract()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Booking.slnx")))
        {
            directory = directory.Parent;
        }

        return File.ReadAllText(Path.Combine(directory!.FullName, "docs", "api", "asyncapi.yaml"));
    }

    [GeneratedRegex(@"^    address: (notification\.[a-z-]+\.v\d+)$")]
    private static partial Regex Address();

    [GeneratedRegex(@"^  [A-Za-z0-9]+:$")]
    private static partial Regex ChannelStart();

    [GeneratedRegex(@"^      (x-[a-z-]+): (.+)$")]
    private static partial Regex Argument();
}
