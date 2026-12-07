using Booking.Domain.Common;

namespace Booking.Application.Abstractions;

/// <summary>
/// Turns a database failure that the domain expects (overlap, concurrent change, violated rule) into a
/// <see cref="DomainError"/>, so the API maps it without knowing the database driver (ADR 0003, ADR 0005).
/// </summary>
public interface IPersistenceErrorTranslator
{
    /// <summary>The matching error, or <see langword="null"/> when the exception is not a known database outcome.</summary>
    DomainError? Translate(Exception exception);
}

/// <summary>Errors raised by the persistence translator; the API contract names their codes.</summary>
public static class PersistenceErrors
{
    public static readonly DomainError RoomUnavailable =
        DomainError.Conflict("room_unavailable", "Room is not available for the requested dates");

    public static readonly DomainError ConcurrencyConflict =
        DomainError.Conflict("concurrency_conflict", "Booking was modified by another request");

    public static readonly DomainError Duplicate =
        DomainError.Conflict("duplicate", "The resource already exists");

    public static readonly DomainError InvalidReference =
        DomainError.Validation("invalid_reference", "The request refers to a resource that does not exist");

    public static readonly DomainError RuleViolated =
        DomainError.Validation("invalid_request", "The request violates a data rule");
}
