using Booking.Application.Abstractions;
using Booking.Domain.Common;

namespace Booking.Application.Hotels;

/// <summary>F-72 (B-10): <c>GET /api/hotels</c>, the hotels a guest can search, for the SPA's hotel selector.</summary>
public sealed record ListHotels;

/// <summary>OpenAPI <c>Hotel</c>. <see cref="TimeZone"/> is the IANA zone of the hotel's calendar (D-09).</summary>
public sealed record HotelDto(int Id, string Name, string City, string TimeZone);

/// <summary>OpenAPI <c>HotelList</c>: every hotel, ordered by id.</summary>
public sealed record HotelListDto(IReadOnlyList<HotelDto> Hotels);

/// <summary>
/// The hotel catalogue. Hotels are reference data that change only with a migration, so implementations may cache
/// them for a few minutes.
/// </summary>
public interface IHotelDirectory
{
    /// <summary>Every hotel, ordered by id.</summary>
    Task<IReadOnlyList<HotelDto>> ListAsync(CancellationToken cancellationToken);
}

public static class HotelDirectoryExtensions
{
    /// <summary>The hotel, or null when the id is unknown.</summary>
    public static async Task<HotelDto?> FindAsync(this IHotelDirectory directory, int hotelId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return (await directory.ListAsync(cancellationToken)).FirstOrDefault(hotel => hotel.Id == hotelId);
    }

    public static async Task<bool> ExistsAsync(this IHotelDirectory directory, int hotelId, CancellationToken cancellationToken) =>
        await directory.FindAsync(hotelId, cancellationToken) is not null;
}

internal sealed class ListHotelsHandler(IHotelDirectory hotels) : IQueryHandler<ListHotels, HotelListDto>
{
    public async Task<Result<HotelListDto>> HandleAsync(ListHotels query, CancellationToken cancellationToken) =>
        Result.Success(new HotelListDto(await hotels.ListAsync(cancellationToken)));
}

/// <summary>Stable error codes of the hotel rules.</summary>
public static class HotelCodes
{
    /// <summary>A <c>hotelId</c> that names no hotel (a 400 on the field, like any other invalid value).</summary>
    public const string UnknownHotel = "unknown_hotel";

    public const string UnknownHotelMessage = "Choose one of the hotels from GET /api/hotels.";
}
