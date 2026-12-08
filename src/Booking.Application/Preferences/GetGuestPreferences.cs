using Booking.Application.Abstractions;
using Booking.Application.Guests;
using Booking.Application.Security;
using Booking.Domain.Common;

namespace Booking.Application.Preferences;

/// <summary>
/// F-70 (B-08): <c>GET /api/guests/{id}/preferences</c>. The guest themself and Admins read them; Staff read them
/// only for a guest who has a booking at the hotel (ADR 0014: "read (own hotel bookings)"; one hotel until F-72).
/// </summary>
public sealed record GetGuestPreferences(Guid GuestId);

/// <summary>Read port of the preferences module (ADR 0003: queries bypass the repository).</summary>
public interface IGuestPreferencesQuery
{
    /// <summary>The guest's preferences; null when the guest has saved none.</summary>
    Task<GuestPreferencesDto?> FindAsync(Guid guestId, CancellationToken cancellationToken);

    /// <summary>True when the guest has at least one booking, in any status (Staff's reason to see the preferences).</summary>
    Task<bool> GuestHasBookingsAsync(Guid guestId, CancellationToken cancellationToken);
}

internal sealed class GetGuestPreferencesHandler(ICurrentUser currentUser, IReferenceData referenceData, IGuestPreferencesQuery preferences)
    : IQueryHandler<GetGuestPreferences, GuestPreferencesDto>
{
    public async Task<Result<GuestPreferencesDto>> HandleAsync(GetGuestPreferences query, CancellationToken cancellationToken)
    {
        // Ownership first: a guest asking for another id gets 403 without a lookup (no existence oracle, as in F-16).
        if (!currentUser.IsAuthenticated || currentUser.Role is not { } role
            || (role == UserRole.Guest && currentUser.GuestId != query.GuestId))
        {
            return Result.Failure<GuestPreferencesDto>(GuestErrors.Forbidden);
        }

        if (!await referenceData.GuestExistsAsync(query.GuestId, cancellationToken))
        {
            return Result.Failure<GuestPreferencesDto>(GuestErrors.GuestNotFound);
        }

        if (role == UserRole.Staff && !await preferences.GuestHasBookingsAsync(query.GuestId, cancellationToken))
        {
            return Result.Failure<GuestPreferencesDto>(GuestErrors.Forbidden);
        }

        var found = await preferences.FindAsync(query.GuestId, cancellationToken);
        return Result.Success(found ?? GuestPreferencesDto.Empty(query.GuestId));
    }
}
