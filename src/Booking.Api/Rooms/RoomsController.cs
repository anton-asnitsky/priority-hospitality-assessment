using System.Globalization;
using Booking.Api.Auth;
using Booking.Api.Errors;
using Booking.Application.Abstractions;
using Booking.Application.Rooms;
using Booking.Application.Validation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Booking.Api.Rooms;

/// <summary><c>GET /api/rooms/availability</c> (R-05, F-12): anonymous, so guests can browse before logging in.</summary>
[ApiController]
[Route("api/rooms")]
public sealed class RoomsController(IQueryHandler<SearchAvailability, AvailabilityResult> searchAvailability) : ControllerBase
{
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>
    /// Dates arrive as strings and are parsed here, so a missing or malformed date is reported under the same
    /// field names (<c>checkIn</c>, <c>checkOut</c>) and shape as the date rules.
    /// </summary>
    [HttpGet("availability")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthSetup.AvailabilitySearchRateLimitPolicy)]
    [ProducesResponseType<AvailabilityResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> SearchAvailability(
        [FromQuery(Name = "checkin")] string[]? checkIn,
        [FromQuery(Name = "checkout")] string[]? checkOut,
        CancellationToken cancellationToken)
    {
        var errors = new List<FieldError>();
        var from = ParseDate(checkIn, "checkIn", errors);
        var to = ParseDate(checkOut, "checkOut", errors);
        if (errors.Count > 0)
        {
            return this.Problem(new ValidationError(errors));
        }

        var result = await searchAvailability.HandleAsync(new SearchAvailability(from, to), cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.Problem(result.Error);
    }

    private static DateOnly ParseDate(string[]? values, string field, List<FieldError> errors)
    {
        if (values is { Length: > 1 })
        {
            // checkin=A&checkin=B is ambiguous: refuse it rather than silently pick one.
            errors.Add(new FieldError(field, "invalid_format", "Give the date once."));
            return default;
        }

        var value = values is { Length: 1 } ? values[0] : null;
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new FieldError(field, "required", "Choose a date."));
            return default;
        }

        if (!DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            errors.Add(new FieldError(field, "invalid_format", "Use a date in the format YYYY-MM-DD."));
        }

        return date;
    }
}
