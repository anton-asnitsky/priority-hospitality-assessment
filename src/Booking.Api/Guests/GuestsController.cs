using System.Globalization;
using Booking.Api.Auth;
using Booking.Api.Errors;
using Booking.Application.Abstractions;
using Booking.Application.Bookings;
using Booking.Application.Validation;
using Booking.Domain.Bookings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Booking.Api.Guests;

/// <summary>Guest endpoints (R-10). Every action needs a token (ADR 0014); ownership is checked in the use cases.</summary>
[ApiController]
[Route("api/guests")]
[Authorize(Policy = AuthPolicies.GuestOrAbove)]
public sealed class GuestsController : ControllerBase
{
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
        [FromServices] IQueryHandler<GetGuestBookings, BookingPage> getGuestBookings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getGuestBookings);

        var errors = new List<FieldError>();
        var statusFilter = ParseStatus(status, errors);
        var pageNumber = ParseInt(page, "page", 1, errors);
        var size = ParseInt(pageSize, "pageSize", GetGuestBookings.DefaultPageSize, errors);
        if (errors.Count > 0)
        {
            return this.Problem(new ValidationError(errors));
        }

        var result = await getGuestBookings.HandleAsync(new GetGuestBookings(id, statusFilter, pageNumber, size), cancellationToken);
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
