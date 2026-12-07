namespace Booking.Infrastructure.Auditing;

/// <summary>
/// The one check for a correlation id before it is stored (event metadata, <c>AuditLog.CorrelationId</c>) or published
/// (outbox envelope): the F-42 format, 1-64 ASCII letters, digits or hyphens. Anything else becomes null, so a caller
/// outside HTTP (a consumer, a tool) can neither fail a save nor store unchecked text.
/// </summary>
internal static class CorrelationIds
{
    public const int MaxLength = 64;

    public static string? Bounded(string? value) =>
        string.IsNullOrEmpty(value) || value.Length > MaxLength || !value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? null
            : value;
}
