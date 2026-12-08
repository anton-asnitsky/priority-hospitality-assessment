using System.Globalization;
using Booking.Api.Auth;
using Booking.Api.Errors;
using Booking.Api.Hotels;
using Booking.Application.Abstractions;
using Booking.Application.Rooms;
using Booking.Application.Validation;
using Booking.Domain.Rooms;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Booking.Api.Rooms;

/// <summary>
/// <c>GET /api/rooms/availability</c> (R-05, F-12): anonymous, so guests can browse before logging in. F-72: an
/// optional <c>hotelId</c>, the Grand Hotel when absent.
/// </summary>
[ApiController]
[Route("api/rooms")]
public sealed class RoomsController(IQueryHandler<SearchAvailability, AvailabilityResult> searchAvailability) : ControllerBase
{
    private const string DateFormat = "yyyy-MM-dd";
    private const int MaxRoomTypeValues = 10;
    private const int MaxPriceLength = 16;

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
        [FromQuery(Name = "roomType")] string[]? roomType,
        [FromQuery(Name = "minPrice")] string[]? minPrice,
        [FromQuery(Name = "maxPrice")] string[]? maxPrice,
        [FromQuery(Name = HotelIdParameter.Name)] string[]? hotelId,
        CancellationToken cancellationToken)
    {
        var errors = new List<FieldError>();
        var from = ParseDate(checkIn, "checkIn", errors);
        var to = ParseDate(checkOut, "checkOut", errors);
        var filter = new RoomFilter(
            ParseRoomTypes(roomType, errors),
            ParsePrice(minPrice, "minPrice", errors),
            ParsePrice(maxPrice, "maxPrice", errors));
        var hotel = HotelIdParameter.Parse(hotelId, errors) ?? Room.DefaultHotelId;
        if (errors.Count > 0)
        {
            return this.Problem(new ValidationError(errors));
        }

        var result = await searchAvailability.HandleAsync(new SearchAvailability(from, to, filter, hotel), cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.Problem(result.Error);
    }

    /// <summary>F-61: <c>roomType</c> may repeat (<c>roomType=Standard&amp;roomType=Suite</c>); names only, any case.</summary>
    private static HashSet<RoomType> ParseRoomTypes(string[]? values, List<FieldError> errors)
    {
        var types = new HashSet<RoomType>();
        if (values is { Length: > MaxRoomTypeValues })
        {
            errors.Add(new FieldError("roomType", "invalid_format", $"Give at most {MaxRoomTypeValues} room types."));
            return types;
        }

        foreach (var value in (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)))
        {
            // Names only: Enum.TryParse would also accept numbers such as "7".
            if (Enum.GetNames<RoomType>().FirstOrDefault(name => string.Equals(name, value.Trim(), StringComparison.OrdinalIgnoreCase)) is { } match)
            {
                types.Add(Enum.Parse<RoomType>(match));
            }
            else
            {
                errors.Add(new FieldError("roomType", "invalid_format", $"Use one of: {string.Join(", ", Enum.GetNames<RoomType>())}."));
                return types;
            }
        }

        return types;
    }

    /// <summary>F-61: a plain decimal such as <c>120</c> or <c>99.50</c>; no sign, exponent or group separators.</summary>
    private static decimal? ParsePrice(string[]? values, string field, List<FieldError> errors)
    {
        if (values is { Length: > 1 })
        {
            errors.Add(new FieldError(field, "invalid_format", "Give the price once."));
            return null;
        }

        var value = values is { Length: 1 } ? values[0] : null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (value.Length > MaxPriceLength
            || !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var price))
        {
            errors.Add(new FieldError(field, "invalid_format", "Use a number such as 120 or 99.50."));
            return null;
        }

        return price;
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
