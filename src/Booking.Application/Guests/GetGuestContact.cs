using Booking.Application.Abstractions;
using Booking.Domain.Common;

namespace Booking.Application.Guests;

/// <summary>
/// F-52 (ADR 0014 section 6, T-51): the minimum a notification needs to reach a guest. Only for service callers
/// with the <c>guests.contact</c> scope (<c>/internal/*</c>); never on the public API.
/// </summary>
public sealed record GetGuestContact(Guid GuestId);

/// <summary><c>booking-internal.yaml</c> <c>GuestContact</c>: e-mail and first name only (data minimisation, ADR 0015).</summary>
public sealed record GuestContactDto(Guid GuestId, string Email, string FirstName)
{
    /// <summary>F-62: never serialised; an erased guest's contact is answered with 410.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Erased { get; init; }
}

/// <summary>Reads one guest's contact fields without tracking.</summary>
public interface IGuestContactQuery
{
    Task<GuestContactDto?> FindAsync(Guid guestId, CancellationToken cancellationToken);
}

public static class GuestErrors
{
    public static readonly DomainError GuestNotFound = DomainError.NotFound("guest_not_found", "Guest not found");

    /// <summary>F-62: the guest was erased (internal contact lookup, HTTP 410; ADR 0015 step 4).</summary>
    public static readonly DomainError GuestErased = DomainError.Gone("guest_erased", "Guest erased");

    /// <summary>ADR 0014, D-04: another guest's data (403, not 404).</summary>
    public static readonly DomainError Forbidden = DomainError.Forbidden("forbidden", "Forbidden");

    /// <summary>F-62: erasure needs every current and future booking cancelled first (HTTP 409).</summary>
    public static readonly DomainError ActiveBookings =
        DomainError.Conflict("guest_has_active_bookings", "Cancel your current and upcoming bookings before erasing your data");
}

internal sealed class GetGuestContactHandler(IGuestContactQuery contacts) : IQueryHandler<GetGuestContact, GuestContactDto>
{
    public async Task<Result<GuestContactDto>> HandleAsync(GetGuestContact query, CancellationToken cancellationToken)
    {
        var contact = await contacts.FindAsync(query.GuestId, cancellationToken);
        return contact switch
        {
            null => Result.Failure<GuestContactDto>(GuestErrors.GuestNotFound),
            // F-62: the notification worker skips the e-mail (ADR 0015 step 4).
            { Erased: true } => Result.Failure<GuestContactDto>(GuestErrors.GuestErased),
            _ => Result.Success(contact),
        };
    }
}
