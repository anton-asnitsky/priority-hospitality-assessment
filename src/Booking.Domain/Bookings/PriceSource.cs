namespace Booking.Domain.Bookings;

/// <summary>
/// Where the charged total of a booking came from (ADR 0008). Stored as text so every booking's price is explainable.
/// <see cref="Static"/> must stay 0: it is the column default (BookingConfiguration) and EF's sentinel, so EF omits
/// it on insert and lets the database write 'Static'; any other member at 0 would be stored as 'Static'.
/// </summary>
public enum PriceSource
{
    /// <summary>The flat $100/night rate (A-02): pricing-api not configured.</summary>
    Static = 0,

    /// <summary>A quote from pricing-api.</summary>
    PricingService = 1,

    /// <summary>pricing-api was configured but gave no usable quote: the static rate was charged (D-05).</summary>
    Fallback = 2,
}
