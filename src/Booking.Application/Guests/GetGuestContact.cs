using Booking.Application.Abstractions;
using Booking.Domain.Common;

namespace Booking.Application.Guests;

/// <summary>
/// F-52 (ADR 0014 section 6, T-51): the minimum a notification needs to reach a guest. Only for service callers
/// with the <c>guests.contact</c> scope (<c>/internal/*</c>); never on the public API.
/// </summary>
public sealed record GetGuestContact(Guid GuestId);

/// <summary><c>booking-internal.yaml</c> <c>GuestContact</c>: e-mail and first name only (data minimisation, ADR 0015).</summary>
public sealed record GuestContactDto(Guid GuestId, string Email, string FirstName);

/// <summary>Reads one guest's contact fields without tracking.</summary>
public interface IGuestContactQuery
{
    Task<GuestContactDto?> FindAsync(Guid guestId, CancellationToken cancellationToken);
}

public static class GuestErrors
{
    public static readonly DomainError GuestNotFound = DomainError.NotFound("guest_not_found", "Guest not found");
}

internal sealed class GetGuestContactHandler(IGuestContactQuery contacts) : IQueryHandler<GetGuestContact, GuestContactDto>
{
    public async Task<Result<GuestContactDto>> HandleAsync(GetGuestContact query, CancellationToken cancellationToken)
    {
        var contact = await contacts.FindAsync(query.GuestId, cancellationToken);
        return contact is null ? Result.Failure<GuestContactDto>(GuestErrors.GuestNotFound) : Result.Success(contact);
    }
}
