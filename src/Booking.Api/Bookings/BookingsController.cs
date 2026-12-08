using Booking.Api.Auth;
using Booking.Api.Errors;
using Booking.Application.Abstractions;
using Booking.Application.Bookings;
using Booking.Application.Validation;
using Booking.Domain.Rooms;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Booking.Api.Bookings;

/// <summary>Booking endpoints (R-06..R-09). Every action needs a token (ADR 0014); ownership is checked in the use cases.</summary>
[ApiController]
[Route("api/bookings")]
[Authorize(Policy = AuthPolicies.GuestOrAbove)]
public sealed class BookingsController : ControllerBase
{
    /// <summary>D-08: the retry key of <c>POST /api/bookings</c>.</summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary><c>POST /api/bookings</c> (F-13): 201 with <c>Location</c>, 404 unknown room, 409 overlap.</summary>
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create(
        CreateBookingRequest request,
        [FromServices] ICommandHandler<CreateBooking, BookingDto> createBooking,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(createBooking);

        // Missing fields are reported per field, like the business rules, instead of defaulting to 0 / 0001-01-01.
        var missing = new List<FieldError>();
        Require(request.RoomId, "roomId", missing);
        Require(request.CheckIn, "checkIn", missing);
        Require(request.CheckOut, "checkOut", missing);
        // D-08: optional; a UUID when present (OpenAPI), so a typo is reported instead of silently not protecting.
        // Read raw: model binding turns an empty header into "no header", which would silently book without protection.
        Guid? key = null;
        if (Request.Headers.TryGetValue(IdempotencyKeyHeader, out var values))
        {
            if (values.Count == 1 && Guid.TryParseExact(values[0], "D", out var parsed))
            {
                key = parsed;
            }
            else
            {
                missing.Add(new FieldError(IdempotencyKeyHeader, "invalid_format", "Idempotency-Key must be a UUID."));
            }
        }

        if (missing.Count > 0)
        {
            return this.Problem(new ValidationError(missing));
        }

        var command = new CreateBooking(
            request.RoomId!.Value, request.CheckIn!.Value, request.CheckOut!.Value, request.GuestId, key, request.HotelId ?? Room.DefaultHotelId);
        var result = await createBooking.HandleAsync(command, cancellationToken);
        return result.IsSuccess
            ? Created($"/api/bookings/{result.Value.Id}", result.Value)
            : this.Problem(result.Error);
    }

    /// <summary><c>GET /api/bookings/{id}</c> (F-14): the owner guest, Staff or Admin; 403 for another guest's booking.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(
        Guid id,
        [FromServices] IQueryHandler<GetBooking, BookingDto> getBooking,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getBooking);
        var result = await getBooking.HandleAsync(new GetBooking(id), cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.Problem(result.Error);
    }

    /// <summary>
    /// <c>PUT /api/bookings/{id}</c> (F-14): full replacement of room and dates; 409 <c>room_unavailable</c>,
    /// <c>booking_not_modifiable</c> (cancelled or started) or <c>concurrency_conflict</c>.
    /// </summary>
    [HttpPut("{id:guid}")]
    [Consumes("application/json")]
    [ProducesResponseType<BookingDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(
        Guid id,
        UpdateBookingRequest request,
        [FromServices] ICommandHandler<UpdateBooking, BookingDto> updateBooking,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(updateBooking);

        var missing = new List<FieldError>();
        Require(request.RoomId, "roomId", missing);
        Require(request.CheckIn, "checkIn", missing);
        Require(request.CheckOut, "checkOut", missing);
        if (missing.Count > 0)
        {
            return this.Problem(new ValidationError(missing));
        }

        var command = new UpdateBooking(id, request.RoomId!.Value, request.CheckIn!.Value, request.CheckOut!.Value);
        var result = await updateBooking.HandleAsync(command, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.Problem(result.Error);
    }

    /// <summary>
    /// <c>DELETE /api/bookings/{id}</c> (F-15): soft delete, 204 also when already cancelled; 409
    /// <c>booking_not_modifiable</c> from the check-in day (the day before is the last day to cancel).
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(
        Guid id,
        [FromServices] ICommandHandler<CancelBooking, bool> cancelBooking,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cancelBooking);
        var result = await cancelBooking.HandleAsync(new CancelBooking(id), cancellationToken);
        return result.IsSuccess ? NoContent() : this.Problem(result.Error);
    }

    private static void Require<T>(T? value, string field, List<FieldError> errors)
        where T : struct
    {
        if (value is null)
        {
            errors.Add(new FieldError(field, "required", "This field is required."));
        }
    }
}

/// <summary>OpenAPI <c>CreateBookingRequest</c>; nullable so a missing field is a 400, not a default value.</summary>
/// <remarks>F-72: <c>hotelId</c> is optional, the Grand Hotel when absent; the room must be one of the hotel's.</remarks>
public sealed record CreateBookingRequest(int? RoomId, DateOnly? CheckIn, DateOnly? CheckOut, Guid? GuestId, int? HotelId = null);

/// <summary>OpenAPI <c>UpdateBookingRequest</c>: the whole stay; the guest cannot be changed.</summary>
public sealed record UpdateBookingRequest(int? RoomId, DateOnly? CheckIn, DateOnly? CheckOut);
