using Microsoft.Extensions.Options;
using Pricing.Api.Domain;

namespace Pricing.Api.Application;

/// <summary><c>GET /api/prices/quote</c> parameters as received (null = missing or malformed).</summary>
public sealed record QuoteRequest(int? HotelId, string? RoomType, DateOnly? CheckIn, DateOnly? CheckOut);

/// <summary>Validation failure: parameter name -> (message, error code), as in booking-api's ValidationProblemDetails.</summary>
public sealed class QuoteValidationException(IReadOnlyDictionary<string, (string Message, string Code)> errors)
    : Exception("The quote request is invalid.")
{
    public IReadOnlyDictionary<string, (string Message, string Code)> Errors { get; } = errors;
}

/// <summary>Quotes a stay (ADR 0008): validates the request, reads occupancy only when the occupancy rule is on.</summary>
public sealed class GetQuote(IOccupancyReader occupancy, IOptionsSnapshot<PricingOptions> options)
{
    public const int DefaultHotelId = 1;

    public async Task<Quote> HandleAsync(QuoteRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = options.Value;
        var errors = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        var hotelId = request.HotelId ?? DefaultHotelId;
        if (hotelId < 1)
        {
            errors["hotelId"] = ("Hotel id must be positive.", "invalid_value");
        }

        var roomType = RoomTypes.All.FirstOrDefault(t => string.Equals(t, request.RoomType, StringComparison.OrdinalIgnoreCase));
        if (request.RoomType is null)
        {
            errors["roomType"] = ("Room type is required.", "required");
        }
        else if (roomType is null)
        {
            errors["roomType"] = ("Room type must be Standard, Deluxe or Suite.", "invalid_value");
        }

        if (request.CheckIn is null)
        {
            errors["checkin"] = ("Check-in is required (yyyy-MM-dd).", "required");
        }

        if (request.CheckOut is null)
        {
            errors["checkout"] = ("Check-out is required (yyyy-MM-dd).", "required");
        }
        else if (request.CheckIn is { } from && request.CheckOut is { } to)
        {
            if (to <= from)
            {
                errors["checkout"] = ("Check-out must be after check-in.", "checkout_after_checkin");
            }
            else if (to.DayNumber - from.DayNumber > settings.MaxNights)
            {
                errors["checkout"] = ($"Stays are limited to {settings.MaxNights} nights.", "max_stay_exceeded");
            }
        }

        if (errors.Count > 0)
        {
            throw new QuoteValidationException(errors);
        }

        var checkIn = request.CheckIn!.Value;
        var checkOut = request.CheckOut!.Value;
        var byNight = settings.Occupancy.Enabled
            ? await occupancy.ReadAsync(hotelId, roomType!, checkIn, checkOut, cancellationToken)
            : new Dictionary<DateOnly, Occupancy>();
        return QuoteCalculator.Calculate(hotelId, roomType!, checkIn, checkOut, settings,
            night => byNight.TryGetValue(night, out var level) ? level : default);
    }
}
