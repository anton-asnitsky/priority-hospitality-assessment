namespace Booking.Domain.Common;

/// <summary>
/// A domain error as a value (ADR 0003): a stable machine-readable <see cref="Code"/>
/// that the API maps to ProblemDetails, plus a developer-facing description.
/// </summary>
public sealed record DomainError(string Code, string Description)
{
    /// <summary>The absence of an error.</summary>
    public static readonly DomainError None = new(string.Empty, string.Empty);
}
