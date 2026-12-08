using Booking.Application.Abstractions;
using Booking.Application.Hotels;
using Booking.Application.Pricing;
using Booking.Application.Validation;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using Booking.Domain.Rooms;
using FluentValidation;

namespace Booking.Application.Rooms;

/// <summary>
/// F-12: rooms free for every night of <c>[CheckIn, CheckOut)</c> in a hotel, optionally narrowed by
/// <see cref="Filter"/> (F-61). F-72: <see cref="HotelId"/> defaults to the Grand Hotel, so a search that names no
/// hotel answers as before.
/// </summary>
public sealed record SearchAvailability(DateOnly CheckIn, DateOnly CheckOut, RoomFilter? Filter = null, int HotelId = Room.DefaultHotelId) : IStayDates
{
    int? IStayDates.StayHotelId => HotelId;
}

/// <summary>
/// F-61 (B-12): optional search filters. <see cref="RoomTypes"/> empty means every type; the price bounds apply to
/// the nightly rate shown on each room (inclusive), in the result's currency.
/// </summary>
public sealed record RoomFilter(IReadOnlySet<RoomType> RoomTypes, decimal? MinPrice, decimal? MaxPrice)
{
    /// <summary>Upper bound accepted for either price (contract <c>maximum</c>).</summary>
    public const decimal MaxPriceValue = 100_000m;

    public static RoomFilter None { get; } = new(new HashSet<RoomType>(), null, null);

    public bool IsEmpty => RoomTypes.Count == 0 && MinPrice is null && MaxPrice is null;

    public bool Matches(AvailableRoom room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return (RoomTypes.Count == 0 || RoomTypes.Contains(room.RoomType))
            && (MinPrice is not { } min || room.NightlyRate >= min)
            && (MaxPrice is not { } max || room.NightlyRate <= max);
    }
}

/// <summary>OpenAPI <c>AvailabilityResponse</c>.</summary>
public sealed record AvailabilityResult(DateOnly CheckIn, DateOnly CheckOut, int Nights, string Currency, IReadOnlyList<AvailableRoom> Rooms);

/// <summary>OpenAPI <c>AvailableRoom</c>.</summary>
public sealed record AvailableRoom(int RoomId, string RoomNumber, RoomType RoomType, decimal NightlyRate, decimal TotalPrice);

internal sealed class SearchAvailabilityValidator : AbstractValidator<SearchAvailability>
{
    public SearchAvailabilityValidator(IHotelClock clock, IHotelDirectory hotels)
    {
        RuleFor(q => q.HotelId)
            .MustAsync(hotels.ExistsAsync).WithErrorCode(HotelCodes.UnknownHotel).WithMessage(HotelCodes.UnknownHotelMessage);
        Include(new StayDatesValidator<SearchAvailability>(clock));

        When(q => q.Filter is not null, () =>
        {
            // Defence in depth: the controller already accepts names only, but other callers could pass (RoomType)42.
            RuleFor(q => q.Filter!.RoomTypes).Must(types => types.All(Enum.IsDefined)).OverridePropertyName("roomType")
                .WithErrorCode("invalid_value").WithMessage("Unknown room type.");
            RuleFor(q => q.Filter!.MinPrice).InclusiveBetween(0m, RoomFilter.MaxPriceValue).OverridePropertyName("minPrice")
                .WithErrorCode("invalid_value").WithMessage($"Use a price from 0 to {RoomFilter.MaxPriceValue:0}.");
            RuleFor(q => q.Filter!.MaxPrice).InclusiveBetween(0m, RoomFilter.MaxPriceValue).OverridePropertyName("maxPrice")
                .WithErrorCode("invalid_value").WithMessage($"Use a price from 0 to {RoomFilter.MaxPriceValue:0}.")
                .DependentRules(() => RuleFor(q => q.Filter!.MaxPrice)
                    .Must((q, max) => q.Filter!.MinPrice is not { } min || max is not { } value || value >= min)
                    .OverridePropertyName("maxPrice")
                    .WithErrorCode("invalid_value").WithMessage("The highest price must not be below the lowest."));
        });
    }
}

internal sealed class SearchAvailabilityHandler(IAvailabilityQuery availability, IPricingProvider pricing, IAvailabilityCache cache)
    : IQueryHandler<SearchAvailability, AvailabilityResult>
{
    /// <summary>The currency of an empty result, when no room was priced (A-02).</summary>
    public const string DefaultCurrency = "USD";

    public async Task<Result<AvailabilityResult>> HandleAsync(SearchAvailability query, CancellationToken cancellationToken)
    {
        // The validator already checked the dates; StayPeriod re-checks the invariant it owns.
        var stay = StayPeriod.Create(query.CheckIn, query.CheckOut);
        if (stay.IsFailure)
        {
            return Result.Failure<AvailabilityResult>(ValidationError.For("checkOut", stay.Error));
        }

        // The cache holds the unfiltered result of a stay (ADR 0013); filters narrow it in memory, so every filter
        // combination shares one entry and one invalidation (F-61). A hotel has tens of rooms, not thousands.
        var result = await cache.GetOrCreateAsync(
            query.HotelId,
            stay.Value,
            token => SearchAsync(query, stay.Value, token),
            cancellationToken);
        var filter = query.Filter ?? RoomFilter.None;
        return Result.Success(filter.IsEmpty ? result : result with { Rooms = [.. result.Rooms.Where(filter.Matches)] });
    }

    private async ValueTask<AvailabilityResult> SearchAsync(SearchAvailability query, StayPeriod stay, CancellationToken cancellationToken)
    {
        var rooms = await availability.FindAvailableRoomsAsync(query.HotelId, stay, cancellationToken);
        // One indicative quote per room type in the result (at most three), requested in parallel (ADR 0008).
        var types = rooms.Select(room => room.RoomType).Distinct().ToList();
        var quotes = await Task.WhenAll(types.Select(type => pricing.QuoteAsync(query.HotelId, type, stay, guestId: null, cancellationToken)));
        var byType = types.Zip(quotes).ToDictionary(pair => pair.First, pair => pair.Second);
        var offers = rooms
            .Select(room => new AvailableRoom(room.Id, room.RoomNumber, room.RoomType, byType[room.RoomType].NightlyRate, byType[room.RoomType].Total))
            .ToList();
        // A mixed result (a quote and a fallback) still shares one currency: both are USD today.
        var currency = quotes.Length > 0 ? quotes[0].Currency : DefaultCurrency;

        return new AvailabilityResult(query.CheckIn, query.CheckOut, stay.Nights, currency, offers);
    }
}
