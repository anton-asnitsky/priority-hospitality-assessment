using Booking.Application.Abstractions;
using Booking.Application.Pricing;
using Booking.Application.Validation;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using Booking.Domain.Rooms;
using FluentValidation;

namespace Booking.Application.Rooms;

/// <summary>F-12: rooms free for every night of <c>[CheckIn, CheckOut)</c> in the Grand Hotel.</summary>
public sealed record SearchAvailability(DateOnly CheckIn, DateOnly CheckOut) : IStayDates;

/// <summary>OpenAPI <c>AvailabilityResponse</c>.</summary>
public sealed record AvailabilityResult(DateOnly CheckIn, DateOnly CheckOut, int Nights, string Currency, IReadOnlyList<AvailableRoom> Rooms);

/// <summary>OpenAPI <c>AvailableRoom</c>.</summary>
public sealed record AvailableRoom(int RoomId, string RoomNumber, RoomType RoomType, decimal NightlyRate, decimal TotalPrice);

internal sealed class SearchAvailabilityValidator : AbstractValidator<SearchAvailability>
{
    public SearchAvailabilityValidator(IHotelClock clock) => Include(new StayDatesValidator<SearchAvailability>(clock));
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

        var result = await cache.GetOrCreateAsync(
            Room.DefaultHotelId,
            stay.Value,
            token => SearchAsync(query, stay.Value, token),
            cancellationToken);
        return Result.Success(result);
    }

    private async ValueTask<AvailabilityResult> SearchAsync(SearchAvailability query, StayPeriod stay, CancellationToken cancellationToken)
    {
        var rooms = await availability.FindAvailableRoomsAsync(Room.DefaultHotelId, stay, cancellationToken);
        var offers = new List<AvailableRoom>(rooms.Count);
        var currency = DefaultCurrency;
        foreach (var room in rooms)
        {
            var quote = await pricing.QuoteAsync(room.RoomType, stay, cancellationToken);
            currency = quote.Currency;
            offers.Add(new AvailableRoom(room.Id, room.RoomNumber, room.RoomType, quote.NightlyRate, quote.Total));
        }

        return new AvailabilityResult(query.CheckIn, query.CheckOut, stay.Nights, currency, offers);
    }
}
