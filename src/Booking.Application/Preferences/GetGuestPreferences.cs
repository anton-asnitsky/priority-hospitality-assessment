using Booking.Application.Abstractions;
using Booking.Application.Guests;
using Booking.Application.Security;
using Booking.Domain.Common;

namespace Booking.Application.Preferences;

/// <summary>
/// F-70 (B-08): <c>GET /api/guests/{id}/preferences</c>. The guest themself and Admins read them; Staff read them
/// only for a guest with a current or recent stay at the hotel (ADR 0014: "read (own hotel bookings)"; one hotel until
/// F-72): a booking that is not cancelled and checks out at most <see cref="StaffWindowDays"/> days before today.
/// Staff and Admins get the preferences without the consent time (API3: what they need only).
/// </summary>
public sealed record GetGuestPreferences(Guid GuestId)
{
    /// <summary>How long after check-out Staff may still read a guest's preferences.</summary>
    public const int StaffWindowDays = 30;
}

/// <summary>Read port of the preferences module (ADR 0003: queries bypass the repository).</summary>
public interface IGuestPreferencesQuery
{
    /// <summary>The guest's preferences; null when the guest has saved none.</summary>
    Task<GuestPreferencesDto?> FindAsync(Guid guestId, CancellationToken cancellationToken);

    /// <summary>
    /// True when the guest has a booking that is not cancelled and checks out on or after <paramref name="checkOutFrom"/>
    /// in one of <paramref name="hotelIds"/> (Staff's reason to see the preferences; F-72: at their own hotels).
    /// </summary>
    Task<bool> GuestHasStaySinceAsync(Guid guestId, DateOnly checkOutFrom, IReadOnlyCollection<int> hotelIds, CancellationToken cancellationToken);
}

internal sealed class GetGuestPreferencesHandler(
    ICurrentUser currentUser, IReferenceData referenceData, IGuestPreferencesQuery preferences, IHotelClock clock)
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

        // Staff get the same 403 for an unknown guest and for one without a recent stay: no existence oracle.
        if (role == UserRole.Staff)
        {
            var from = clock.Today.AddDays(-GetGuestPreferences.StaffWindowDays);
            // F-72 (T-20): only a stay at one of the Staff member's hotels; a token without hotels reaches none.
            if (currentUser.HotelIds.Count == 0
                || !await preferences.GuestHasStaySinceAsync(query.GuestId, from, currentUser.HotelIds, cancellationToken))
            {
                return Result.Failure<GuestPreferencesDto>(GuestErrors.Forbidden);
            }
        }

        if (!await referenceData.GuestExistsAsync(query.GuestId, cancellationToken))
        {
            return Result.Failure<GuestPreferencesDto>(GuestErrors.GuestNotFound);
        }

        var found = await preferences.FindAsync(query.GuestId, cancellationToken) ?? GuestPreferencesDto.Empty(query.GuestId);
        return Result.Success(role == UserRole.Guest ? found : found with { DietaryConsentAt = null });
    }
}
