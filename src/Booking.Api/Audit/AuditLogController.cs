using System.Globalization;
using Booking.Api.Auth;
using Booking.Api.Errors;
using Booking.Application.Abstractions;
using Booking.Application.Audit;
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
public sealed class AuditLogController : ControllerBase
{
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
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getAuditLog);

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

        var result = await getAuditLog.HandleAsync(query, cancellationToken);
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

        // An explicit offset or Z is required: a bare local time would be ambiguous (D-09: instants are UTC).
        var hasOffset = value.EndsWith('Z') || value.EndsWith('z') || (value.Length > 6 && (value[^6] == '+' || value[^6] == '-'));
        if (hasOffset && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant))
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
}
