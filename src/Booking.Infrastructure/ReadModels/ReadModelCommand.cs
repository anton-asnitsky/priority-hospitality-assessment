using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Booking.Infrastructure.ReadModels;

/// <summary>
/// F-55 operator command (ADR 0007 "Rebuild strategy"): <c>booking-api projections rebuild</c> replays the event store
/// into the read models, <c>booking-api projections verify</c> only reports drift (exit code 3 when there is any).
/// Connects as the owner with <c>ConnectionStrings__BookingMigrator</c>, like the migrate step; the runtime role may
/// not delete history rows. Example, with the variable exported in the shell (not typed inline): <c>docker compose run --rm -e ConnectionStrings__BookingMigrator booking-api projections verify</c>.
/// </summary>
public static class ReadModelCommand
{
    public const string ConnectionName = "BookingMigrator";

    /// <returns>The exit code when <paramref name="args"/> is a projections command; null to start the API.</returns>
    public static async Task<int?> TryRunAsync(string[] args, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        if (args is not ["projections", var verb])
        {
            return null;
        }

        var connectionString = Environment.GetEnvironmentVariable($"ConnectionStrings__{ConnectionName}");
        if (string.IsNullOrWhiteSpace(connectionString) || verb is not ("rebuild" or "verify"))
        {
            await output.WriteLineAsync(
                $"usage: projections rebuild|verify (needs ConnectionStrings__{ConnectionName}, the schema owner)");
            return 2;
        }

        try
        {
            return await RunAsync(verb, connectionString, output, cancellationToken);
        }
        catch (NpgsqlException exception)
        {
            // The state and a short reason only: no stack trace, never the connection string.
            var state = (exception as PostgresException)?.SqlState ?? "connection";
            await output.WriteLineAsync($"projections {verb} failed ({state}): {exception.GetType().Name}");
            return 1;
        }
    }

    private static async Task<int> RunAsync(string verb, string connectionString, TextWriter output, CancellationToken cancellationToken)
    {
        await using var db = new BookingDbContext(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(connectionString).Options);
        if (verb == "verify")
        {
            var drift = await ReadModelRebuilder.VerifyAsync(db, cancellationToken);
            foreach (var line in drift)
            {
                await output.WriteLineAsync(line);
            }

            await output.WriteLineAsync(drift.Count == 0 ? "read models match the event store" : $"{drift.Count} differences");
            return drift.Count == 0 ? 0 : 3;
        }

        var result = await ReadModelRebuilder.RebuildAsync(db, cancellationToken);
        await output.WriteLineAsync(
            $"rebuilt {result.HistoryRows} history rows and {result.OccupiedNights} occupied nights from {result.Streams} streams; " +
            $"{result.Drift.Count} differences fixed");
        return 0;
    }
}
