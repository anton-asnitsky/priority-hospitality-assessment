using Booking.Application.Abstractions;
using Booking.Domain.Common;

namespace Booking.Application.Rooms;

/// <summary>
/// F-53 (ADR 0008, events README): the room inventory that Pricing (occupancy rules) and later Analytics bootstrap
/// from before they follow <c>RoomInventoryChanged</c>. Only for service callers with the <c>rooms.read</c> scope
/// (<c>/internal/*</c>). Rooms are reference data, no personal data.
/// </summary>
public sealed record ListRoomInventory;

/// <summary><c>booking-internal.yaml</c> <c>RoomInventoryItem</c>; same fields as <c>room-inventory-changed.v1</c> data.</summary>
public sealed record RoomInventoryItemDto(int HotelId, int RoomId, string RoomNumber, string RoomType, string Status);

/// <summary><c>booking-internal.yaml</c> <c>RoomInventory</c>: every room of every hotel, ordered by hotel and room id.</summary>
public sealed record RoomInventoryDto(IReadOnlyList<RoomInventoryItemDto> Rooms);

/// <summary>Reads all rooms without tracking.</summary>
public interface IRoomInventoryQuery
{
    Task<IReadOnlyList<RoomInventoryItemDto>> ListAsync(CancellationToken cancellationToken);
}

internal sealed class ListRoomInventoryHandler(IRoomInventoryQuery rooms) : IQueryHandler<ListRoomInventory, RoomInventoryDto>
{
    public async Task<Result<RoomInventoryDto>> HandleAsync(ListRoomInventory query, CancellationToken cancellationToken) =>
        Result.Success(new RoomInventoryDto(await rooms.ListAsync(cancellationToken)));
}
