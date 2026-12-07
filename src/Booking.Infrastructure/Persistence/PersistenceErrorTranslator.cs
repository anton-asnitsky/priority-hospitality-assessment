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
}
