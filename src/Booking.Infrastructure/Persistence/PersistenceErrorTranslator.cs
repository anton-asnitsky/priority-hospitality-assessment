using Booking.Application.Abstractions;
using Booking.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Booking.Infrastructure.Persistence;

/// <summary>
/// Maps PostgreSQL outcomes to domain errors (ADR 0005: the exclusion constraint is the last line of defence
/// against double booking). Messages and constraint names never leave this class (no internals in responses).
/// </summary>
public sealed partial class PersistenceErrorTranslator(ILogger<PersistenceErrorTranslator>? logger = null) : IPersistenceErrorTranslator
{
    public DomainError? Translate(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (Find<PostgresException>(exception) is { SqlState: PostgresErrorCodes.UniqueViolation } taken
            && taken.ConstraintName == BookingConstraints.RoomNight && logger is not null)
        {
            LogOccupancyDrift(logger);
        }

        // F-62: the guest was erased while a new booking for them waited for the guest's lock.
        if (exception is Guests.GuestErasedException)
        {
            return Application.Bookings.BookingErrors.GuestNotFound;
        }

        if (exception is DbUpdateConcurrencyException)
        {
            return PersistenceErrors.ConcurrencyConflict;
        }

        var postgres = Find<PostgresException>(exception);
        return postgres?.SqlState switch
        {
            PostgresErrorCodes.ExclusionViolation when postgres.ConstraintName == BookingConstraints.NoOverlap
                => PersistenceErrors.RoomUnavailable,
            PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected => PersistenceErrors.ConcurrencyConflict,
            // F-54: two writers computed the same next stream version; whichever statement EF ran first, the loser
            // is a concurrent change of the booking, the same answer as the xmin check on the Bookings row.
            PostgresErrorCodes.UniqueViolation when postgres.ConstraintName == BookingConstraints.StreamVersion
                => PersistenceErrors.ConcurrencyConflict,
            // F-55: EF writes the booking row (and its exclusion constraint) first, so a taken room-night here means
            // the occupancy read model holds nights no booking holds any more: drift. The caller still gets 409, and
            // the warning points the operator to `projections verify`.
            PostgresErrorCodes.UniqueViolation when postgres.ConstraintName == BookingConstraints.RoomNight
                => PersistenceErrors.RoomUnavailable,
            PostgresErrorCodes.UniqueViolation => PersistenceErrors.Duplicate,
            PostgresErrorCodes.ForeignKeyViolation => PersistenceErrors.InvalidReference,
            PostgresErrorCodes.CheckViolation => PersistenceErrors.RuleViolated,
            _ => null,
        };
    }

    [LoggerMessage(EventId = 5501, Level = LogLevel.Warning,
        Message = "A room-night is held in read.RoomNightOccupancy but not by a booking; run `projections verify`")]
    private static partial void LogOccupancyDrift(ILogger logger);

    /// <summary>A deadlock victim (40P01), possibly wrapped by EF Core's "transient failure" exception.</summary>
    public static bool IsDeadlock(Exception exception) =>
        Find<PostgresException>(exception)?.SqlState == PostgresErrorCodes.DeadlockDetected;

    private static T? Find<T>(Exception exception)
        where T : Exception
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is T match)
            {
                return match;
            }
        }

        return null;
    }
}

/// <summary>Names of database constraints that the application gives a meaning to.</summary>
public static class BookingConstraints
{
    /// <summary>Exclusion constraint of the initial migration: no two non-cancelled bookings of a room overlap.</summary>
    public const string NoOverlap = "EX_Bookings_Room_NoOverlap";

    /// <summary>F-54: unique (<c>StreamId</c>, <c>StreamVersion</c>) of the event store, optimistic concurrency on a stream.</summary>
    public const string StreamVersion = "IX_BookingEvents_StreamId_StreamVersion";

    /// <summary>F-55: primary key (<c>RoomId</c>, <c>Night</c>) of <c>read.RoomNightOccupancy</c>.</summary>
    public const string RoomNight = ReadModels.ReadModelNames.OccupancyKey;
}
