using Booking.Domain.Common;

namespace Booking.Application.Validation;

/// <summary>One failed rule on one request field (field name in camelCase, as on the wire).</summary>
public sealed record FieldError(string Field, string Code, string Message);

/// <summary>
/// A request that failed validation: <c>validation_failed</c> with its field errors. The API writes it as
/// <c>ValidationProblemDetails</c> with <c>errors</c> (messages) and <c>errorCodes</c> (stable codes) per field.
/// </summary>
public sealed record ValidationError : DomainError
{
    public const string ValidationFailedCode = "validation_failed";

    public ValidationError(IReadOnlyList<FieldError> errors)
        : base(ValidationFailedCode, "One or more validation errors occurred.", ErrorType.Validation)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count == 0)
        {
            throw new ArgumentException("A validation error needs at least one field error.", nameof(errors));
        }

        Errors = errors;
    }

    public IReadOnlyList<FieldError> Errors { get; }

    /// <summary>A field error for a domain rule, e.g. <see cref="Domain.Bookings.StayPeriod"/>'s.</summary>
    public static ValidationError For(string field, DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new([new FieldError(field, error.Code, error.Description)]);
    }

    public bool Equals(ValidationError? other) =>
        other is not null && base.Equals(other) && Errors.SequenceEqual(other.Errors);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Errors.Count);
}
