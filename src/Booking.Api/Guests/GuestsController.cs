using System.Globalization;
using Booking.Api.Auth;
using Booking.Api.Errors;
using Booking.Api.Hotels;
using Booking.Application.Abstractions;
using Booking.Application.Bookings;
using Booking.Application.Guests;
using Booking.Application.Security;
using Booking.Application.Validation;
using Booking.Domain.Bookings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Booking.Api.Guests;

/// <summary>Guest endpoints (R-10). Every action needs a token (ADR 0014); ownership is checked in the use cases.</summary>
[ApiController]
[Route("api/guests")]
[Authorize(Policy = AuthPolicies.GuestOrAbove)]
public sealed partial class GuestsController(ILogger<GuestsController> logger) : ControllerBase
{
    /// <summary>
    /// <c>GET /api/guests/{id}/export</c> (F-62, GDPR Art. 15/20, ADR 0015): the guest's data as a JSON download. Self or
    /// Admin; 3 per hour per user; never cached; every export is audited in the security log.
    /// </summary>
    [HttpGet("{id:guid}/export")]
    [EnableRateLimiting(AuthSetup.GuestExportRateLimitPolicy)]
    [Produces("application/json")]
    [ProducesResponseType<GuestExport>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Export(
        Guid id,
        [FromServices] IQueryHandler<ExportGuest, GuestExport> exportGuest,
        [FromServices] ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(exportGuest);
        ArgumentNullException.ThrowIfNull(currentUser);

        Response.Headers.CacheControl = "no-store";
        var result = await exportGuest.HandleAsync(new ExportGuest(id), cancellationToken);
        LogExport(logger, currentUser.UserId, currentUser.Role, id, result.IsSuccess);
        if (result.IsFailure)
        {
            return this.Problem(result.Error);
        }

        var fileName = $"guest-export-{result.Value.ExportedAt.UtcDateTime:yyyy-MM-dd}.json";
        Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
        return Ok(result.Value);
    }

    /// <summary>
    /// <c>DELETE /api/guests/{id}</c> (F-62, GDPR Art. 17, ADR 0015): anonymises the guest's personal data; bookings and
    /// audit keep the id. Body <c>{"confirm":"ERASE"}</c>. 204 also when already erased; 409 while a booking is current
    /// or upcoming. Self or Admin.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [Consumes("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Erase(
        Guid id,
        [FromBody] EraseGuestRequest request,
        [FromServices] ICommandHandler<EraseGuest, bool> eraseGuest,
        [FromServices] ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(eraseGuest);
        ArgumentNullException.ThrowIfNull(currentUser);

        var result = await eraseGuest.HandleAsync(new EraseGuest(id, request.Confirm), cancellationToken);
        if (result.IsFailure)
        {
            return this.Problem(result.Error);
        }

        if (result.Value)
        {
            // ADR 0015 step 6: a security event with the actor, never the erased data.
            LogErased(logger, currentUser.UserId, currentUser.Role, id);
        }

        return NoContent();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Security: guest {GuestId} erased by user {ActorId} ({ActorRole})")]
    private static partial void LogErased(ILogger logger, Guid? actorId, UserRole? actorRole, Guid guestId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Security: export of guest {GuestId} by user {ActorId} ({ActorRole}), allowed {Allowed}")]
    private static partial void LogExport(ILogger logger, Guid? actorId, UserRole? actorRole, Guid guestId, bool allowed);

    /// <summary>
    /// <c>GET /api/guests/{id}/bookings</c> (F-16): newest check-in first. Query values arrive as strings and are
    /// parsed here, so a malformed value is a field error (<c>invalid_format</c>) like every other input.
    /// </summary>
    [HttpGet("{id:guid}/bookings")]
    [ProducesResponseType<BookingPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBookings(
        Guid id,
        [FromQuery(Name = "status")] string[]? status,
        [FromQuery(Name = "page")] string[]? page,
        [FromQuery(Name = "pageSize")] string[]? pageSize,
        [FromQuery(Name = HotelIdParameter.Name)] string[]? hotelId,
        [FromServices] IQueryHandler<GetGuestBookings, BookingPage> getGuestBookings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getGuestBookings);

        var errors = new List<FieldError>();
        var statusFilter = ParseStatus(status, errors);
        var pageNumber = ParseInt(page, "page", 1, errors);
        var size = ParseInt(pageSize, "pageSize", GetGuestBookings.DefaultPageSize, errors);
        var hotel = HotelIdParameter.Parse(hotelId, errors);
        if (errors.Count > 0)
        {
            return this.Problem(new ValidationError(errors));
        }

        var result = await getGuestBookings.HandleAsync(new GetGuestBookings(id, statusFilter, pageNumber, size, hotel), cancellationToken);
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

    private static BookingStatus? ParseStatus(string[]? values, List<FieldError> errors)
    {
        var value = Single(values, "status", errors);
        if (value is null)
        {
            return null;
        }

        // Names only: Enum.TryParse would also accept numbers such as "7".
        if (Enum.GetNames<BookingStatus>().FirstOrDefault(name => string.Equals(name, value, StringComparison.OrdinalIgnoreCase)) is { } match)
        {
            return Enum.Parse<BookingStatus>(match);
        }

        errors.Add(new FieldError("status", "invalid_format", $"Use one of: {string.Join(", ", Enum.GetNames<BookingStatus>())}."));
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

/// <summary>Body of <c>DELETE /api/guests/{id}</c>: <c>{"confirm":"ERASE"}</c>.</summary>
public sealed record EraseGuestRequest(string? Confirm);
