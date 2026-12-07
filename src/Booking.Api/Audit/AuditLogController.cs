using System.Globalization;
using Booking.Api.Auth;
using Booking.Api.Errors;
using Booking.Application.Abstractions;
using Booking.Application.Audit;
using Booking.Application.Security;
using Booking.Application.Validation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Booking.Api.Audit;

/// <summary>
/// <c>GET /api/audit-log</c> (F-45, ADR 0014 section 3): Admin only. Staff and Guests get 403 from the
/// <c>AdminOnly</c> policy before the use case runs; the use case refuses non-admins again (defence in depth).
/// </summary>
[ApiController]
[Route("api/audit-log")]
[Authorize(Policy = AuthPolicies.AdminOnly)]
public sealed partial class AuditLogController(ILogger<AuditLogController> logger) : ControllerBase
{
    private static readonly string[] InstantFormats = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"];

    /// <summary>
    /// Newest first. Query values arrive as strings and are parsed here, so a malformed value is a field error
    /// (<c>invalid_format</c>) like every other input. <c>from</c> and <c>to</c> are RFC 3339 instants with an offset.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<AuditLogPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Get(
        [FromQuery(Name = "entityType")] string[]? entityType,
        [FromQuery(Name = "entityId")] string[]? entityId,
        [FromQuery(Name = "from")] string[]? from,
        [FromQuery(Name = "to")] string[]? to,
        [FromQuery(Name = "page")] string[]? page,
        [FromQuery(Name = "pageSize")] string[]? pageSize,
        [FromServices] IQueryHandler<GetAuditLog, AuditLogPage> getAuditLog,
        [FromServices] ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getAuditLog);
        ArgumentNullException.ThrowIfNull(currentUser);

        var errors = new List<FieldError>();
        var query = new GetAuditLog(
            Single(entityType, "entityType", errors),
            Single(entityId, "entityId", errors),
            ParseInstant(from, "from", errors),
            ParseInstant(to, "to", errors),
            ParseInt(page, "page", 1, errors),
            ParseInt(pageSize, "pageSize", GetAuditLog.DefaultPageSize, errors));
        if (errors.Count > 0)
        {
            return this.Problem(new ValidationError(errors));
        }

        // The trail is sensitive: never cached by the browser or a proxy.
        Response.Headers.CacheControl = "no-store";
        var result = await getAuditLog.HandleAsync(query, cancellationToken);
        if (result.IsSuccess)
        {
            // Reading the audit log is itself a security event (ASVS V16): the caller's sub and the filters, no
            // personal data; the correlation id comes from the request log scope.
            LogAuditLogRead(logger, currentUser.UserId, query.EntityType, query.EntityId, query.From, query.To, query.Page, query.PageSize);
        }

        return result.IsSuccess ? Ok(result.Value) : this.Problem(result.Error);
    }

    private static string? Single(string[]? values, string field, List<FieldError> errors)
    {
        if (values is { Length: > 1 })
        {
            errors.Add(new FieldError(field, "invalid_format", "Give the value once."));
            return null;
        }

        return values is { Length: 1 } && !string.IsNullOrWhiteSpace(values[0]) ? values[0] : null;
    }

    private static DateTimeOffset? ParseInstant(string[]? values, string field, List<FieldError> errors)
    {
        var value = Single(values, field, errors);
        if (value is null)
        {
            return null;
        }

        // RFC 3339 with an explicit offset or Z only: a date or a bare local time would be read in the server's
        // zone (D-09: instants are UTC).
        if (DateTimeOffset.TryParseExact(value, InstantFormats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var instant))
        {
            return instant;
        }

        errors.Add(new FieldError(field, "invalid_format", "Use an RFC 3339 date-time with an offset, e.g. 2027-01-01T00:00:00Z."));
        return null;
    }

    private static int ParseInt(string[]? values, string field, int defaultValue, List<FieldError> errors)
    {
        var value = Single(values, field, errors);
        if (value is null)
        {
            return defaultValue;
        }

        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        errors.Add(new FieldError(field, "invalid_format", "Use a whole number."));
        return defaultValue;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Audit log read by {UserId}: entityType {EntityType}, entityId {EntityId}, from {From}, to {To}, page {Page}, pageSize {PageSize}")]
    private static partial void LogAuditLogRead(ILogger logger, Guid? userId, string? entityType, string? entityId, DateTimeOffset? from, DateTimeOffset? to, int page, int pageSize);
}
