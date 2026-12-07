using Booking.Application.Abstractions;
using Booking.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Booking.Infrastructure.Persistence;

/// <summary>
/// Maps PostgreSQL outcomes to domain errors (ADR 0005: the exclusion constraint is the last line of defence
/// against double booking). Messages and constraint names never leave this class (no internals in responses).
/// </summary>
public sealed class PersistenceErrorTranslator : IPersistenceErrorTranslator
{
    public DomainError? Translate(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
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
            // F-55: the occupancy read model's key is a second guard against two bookings of one room-night; when EF
            // writes it before the booking row, the loser sees it before the exclusion constraint. Same answer.
            PostgresErrorCodes.UniqueViolation when postgres.ConstraintName == BookingConstraints.RoomNight
                => PersistenceErrors.RoomUnavailable,
            PostgresErrorCodes.UniqueViolation => PersistenceErrors.Duplicate,
            PostgresErrorCodes.ForeignKeyViolation => PersistenceErrors.InvalidReference,
            PostgresErrorCodes.CheckViolation => PersistenceErrors.RuleViolated,
            _ => null,
        };
    }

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
