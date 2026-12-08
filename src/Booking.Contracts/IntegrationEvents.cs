using System.Text.Json.Serialization;

namespace Booking.Contracts;

/// <summary>
/// Envelope v1 (<c>docs/architecture/events/envelope.v1.schema.json</c>). <see cref="Data"/> is kept as raw JSON so
/// a consumer reads the envelope first and the payload by <see cref="EventType"/> and <see cref="Version"/>.
/// </summary>
public sealed record EventEnvelope(
    Guid EventId,
    string EventType,
    int Version,
    DateTimeOffset OccurredAt,
    string CorrelationId,
    string? CausationId,
    string Producer,
    string StreamId,
    int StreamVersion,
    System.Text.Json.JsonElement Data);

/// <summary>Exchange, routing keys and event names of the booking service (<c>docs/api/asyncapi.yaml</c>).</summary>
public static class BookingEvents
{
    public const string Exchange = "booking.events";
    public const string Producer = "booking";

    public const string Created = "BookingCreated";
    public const string DatesChanged = "BookingDatesChanged";
    public const string Cancelled = "BookingCancelled";

    public const string CreatedRoutingKey = "booking-created.v1";
    public const string DatesChangedRoutingKey = "booking-dates-changed.v1";
    public const string CancelledRoutingKey = "booking-cancelled.v1";

    /// <summary>F-62 (GDPR, ADR 0015): published on the same exchange, stream <c>guest-{id}</c>.</summary>
    public const string GuestErased = "GuestErased";
    public const string GuestErasedRoutingKey = "guest-erased.v1";

    public const string StreamPrefix = "booking-";

    public static string StreamId(Guid bookingId) => $"{StreamPrefix}{bookingId}";
}

/// <summary>
/// <c>guest-erased.v1</c> data (<c>guest-erased.v1.schema.json</c>): ids, a time and a role, no personal data. Every
/// consumer deletes or pseudonymises what it holds for <see cref="GuestId"/>.
/// </summary>
public sealed record GuestErasedV1(Guid GuestId, DateTimeOffset ErasedAt, string RequestedByRole, IReadOnlyList<string> LegalHoldRetained);

/// <summary><c>booking-created.v1</c> data.</summary>
public sealed record BookingCreatedV1(
    Guid BookingId,
    int HotelId,
    Guid GuestId,
    int RoomId,
    string RoomNumber,
    string RoomType,
    DateOnly CheckIn,
    DateOnly CheckOut,
    int Nights,
    string Status,
    decimal TotalAmount,
    string Currency,
    string PriceSource,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CreatedByRole);

/// <summary>Room, dates and total of a stay in <c>booking-dates-changed.v1</c>.</summary>
public sealed record BookingStayV1(int RoomId, string RoomNumber, string RoomType, DateOnly CheckIn, DateOnly CheckOut, int Nights, decimal TotalAmount);

/// <summary><c>booking-dates-changed.v1</c> data: the current and the previous stay.</summary>
public sealed record BookingDatesChangedV1(
    Guid BookingId,
    int HotelId,
    Guid GuestId,
    BookingStayV1 Current,
    BookingStayV1 Previous,
    string Currency,
    string PriceSource,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ChangedByRole);

/// <summary><c>booking-cancelled.v1</c> data.</summary>
public sealed record BookingCancelledV1(
    Guid BookingId,
    int HotelId,
    Guid GuestId,
    int RoomId,
    string RoomType,
    DateOnly CheckIn,
    DateOnly CheckOut,
    int Nights,
    decimal TotalAmount,
    string Currency,
    DateTimeOffset CancelledAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CancelledByRole);
