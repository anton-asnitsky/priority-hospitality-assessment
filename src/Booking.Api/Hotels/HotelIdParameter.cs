using System.Globalization;
using Booking.Application.Validation;

namespace Booking.Api.Hotels;

/// <summary>F-72: the optional <c>hotelId</c> query parameter, parsed like the other query values (a field error on bad input).</summary>
internal static class HotelIdParameter
{
    public const string Name = "hotelId";

    /// <summary>The longest accepted value (<c>int.MaxValue</c> has 10 digits).</summary>
    private const int MaxLength = 10;

    /// <returns>The id, or null when the parameter is absent or blank.</returns>
    public static int? Parse(string[]? values, List<FieldError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (values is { Length: > 1 })
        {
            errors.Add(new FieldError(Name, "invalid_format", "Give the hotel once."));
            return null;
        }

        var value = values is { Length: 1 } ? values[0] : null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        // Digits only (no sign or spaces); 0 and other unknown ids are refused by the use case as unknown_hotel.
        if (value.Length > MaxLength || !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            errors.Add(new FieldError(Name, "invalid_format", "Use a hotel id such as 1."));
            return null;
        }

        return id;
    }
}
