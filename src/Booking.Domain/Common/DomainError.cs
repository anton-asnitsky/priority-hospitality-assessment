namespace Booking.Domain.Common;

/// <summary>
/// A domain error as a value (ADR 0003): a stable machine-readable <see cref="Code"/>
/// (snake_case, the ProblemDetails <c>code</c>), a short human-readable <see cref="Description"/>
/// and the <see cref="Type"/> that the API maps to an HTTP status in one place (F-17).
/// Not sealed: the application layer adds a validation error that carries field errors.
/// </summary>
public record DomainError(string Code, string Description, ErrorType Type = ErrorType.Failure)
{
    /// <summary>The absence of an error.</summary>
    public static readonly DomainError None = new(string.Empty, string.Empty);

    public static DomainError Validation(string code, string description) => new(code, description, ErrorType.Validation);

    public static DomainError NotFound(string code, string description) => new(code, description, ErrorType.NotFound);

    public static DomainError Conflict(string code, string description) => new(code, description, ErrorType.Conflict);

    public static DomainError Forbidden(string code, string description) => new(code, description, ErrorType.Forbidden);

    public static DomainError Unauthorized(string code, string description) => new(code, description, ErrorType.Unauthorized);

    public static DomainError Unprocessable(string code, string description) => new(code, description, ErrorType.Unprocessable);

    public static DomainError Gone(string code, string description) => new(code, description, ErrorType.Gone);
}

/// <summary>Kind of a <see cref="DomainError"/>; decides the HTTP status (400, 401, 403, 404, 409, 410, 422, 500).</summary>
public enum ErrorType
{
    /// <summary>Unexpected failure of a rule that has no better kind: HTTP 500.</summary>
    Failure,

    /// <summary>The request is invalid: HTTP 400.</summary>
    Validation,

    /// <summary>A referenced resource does not exist: HTTP 404.</summary>
    NotFound,

    /// <summary>The request conflicts with the current state: HTTP 409.</summary>
    Conflict,

    /// <summary>The caller may not act on the resource: HTTP 403.</summary>
    Forbidden,

    /// <summary>The caller could not be authenticated (e.g. wrong credentials): HTTP 401.</summary>
    Unauthorized,

    /// <summary>Well-formed but cannot be processed as sent (e.g. an idempotency key reused with another body): HTTP 422.</summary>
    Unprocessable,

    /// <summary>The resource existed but was removed for good (F-62: an erased guest): HTTP 410.</summary>
    Gone,
}
