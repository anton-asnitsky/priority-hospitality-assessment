using Booking.Application.Abstractions;
using Booking.Application.Preferences;
using Booking.Application.Security;
using Booking.Domain.Common;
using Booking.Domain.Guests;
using FluentValidation;

namespace Booking.Application.Guests;

/// <summary>
/// F-62 (B-17, GDPR Art. 17, ADR 0015): <c>DELETE /api/guests/{id}</c> anonymises the guest's personal data in place.
/// Bookings, the event store and the audit log keep the pseudonymous id (legal obligation). Self or Admin only.
/// </summary>
public sealed record EraseGuest(Guid GuestId, string? Confirm)
{
    /// <summary>The body must say <c>{"confirm":"ERASE"}</c>: an erasure cannot be undone.</summary>
    public const string ConfirmationWord = "ERASE";
}

/// <summary>Write port for the guest aggregate and its erasure (ADR 0003: repositories only for aggregates).</summary>
public interface IGuestRepository
{
    /// <summary>
    /// Opens the erasure's transaction holding the guest's lock, which new bookings of the guest also take: the
    /// active-bookings check and the erasure cannot interleave with a booking, and concurrent erasures run one by one.
    /// </summary>
    Task<IGuestErasureScope> BeginErasureAsync(Guid guestId, CancellationToken cancellationToken);

    /// <summary>The guest, tracked for changes; null when the id is unknown.</summary>
    Task<Guest?> FindAsync(Guid guestId, CancellationToken cancellationToken);

    /// <summary>
    /// True when the guest has a booking that is not cancelled and not over yet (check-out after
    /// <paramref name="today"/>, hotel time zone): those must be cancelled before erasure.
    /// </summary>
    Task<bool> HasActiveBookingsAsync(Guid guestId, DateOnly today, CancellationToken cancellationToken);

    /// <summary>Adds the <c>ErasedGuests</c> tombstone to the same unit of work.</summary>
    void AddTombstone(Guid guestId, DateTimeOffset erasedAt);
}

/// <summary>The erasure's transaction; disposing without <see cref="CommitAsync"/> rolls it back.</summary>
public interface IGuestErasureScope : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>
/// ADR 0015 step 4: erased guests may not use their tokens or sign in again. Answers from a short cache; an erasure
/// on this instance is known at once.
/// </summary>
public interface IErasedGuests
{
    Task<bool> IsErasedAsync(Guid guestId, CancellationToken cancellationToken);

    void MarkErased(Guid guestId);
}

internal sealed class EraseGuestValidator : AbstractValidator<EraseGuest>
{
    public EraseGuestValidator()
    {
        RuleFor(c => c.Confirm).Equal(EraseGuest.ConfirmationWord, StringComparer.Ordinal).WithErrorCode("invalid_value")
            .WithMessage($"Type {EraseGuest.ConfirmationWord} to confirm: erasure cannot be undone.");
    }
}

internal sealed class EraseGuestHandler(
    ICurrentUser currentUser,
    IGuestRepository guests,
    IErasedGuests erasedGuests,
    IGuestPreferencesRepository preferences,
    IUnitOfWork unitOfWork,
    IHotelClock clock) : ICommandHandler<EraseGuest, bool>
{
    /// <returns>True when erased now, false when the guest was already erased (idempotent 204).</returns>
    public async Task<Result<bool>> HandleAsync(EraseGuest command, CancellationToken cancellationToken)
    {
        // Ownership first (no existence oracle for guests); Staff may not erase (ADR 0015: self or Admin).
        if (!GuestPrivacyAccess.CanAccess(currentUser, command.GuestId))
        {
            return Result.Failure<bool>(GuestErrors.Forbidden);
        }

        if (currentUser.Role is not { } role)
        {
            return Result.Failure<bool>(GuestErrors.Forbidden);
        }

        // Everything below runs under the guest's lock, so a concurrent erasure finds the guest erased (204) and a
        // concurrent booking either committed before the check (409) or waits and then finds the guest gone.
        await using var scope = await guests.BeginErasureAsync(command.GuestId, cancellationToken);
        var guest = await guests.FindAsync(command.GuestId, cancellationToken);
        if (guest is null)
        {
            return Result.Failure<bool>(GuestErrors.GuestNotFound);
        }

        if (guest.IsErased)
        {
            return Result.Success(false);
        }

        if (await guests.HasActiveBookingsAsync(guest.Id, clock.Today, cancellationToken))
        {
            return Result.Failure<bool>(GuestErrors.ActiveBookings);
        }

        var now = clock.UtcNow.ToUniversalTime();
        guest.Erase(now, role.ToString());
        guests.AddTombstone(guest.Id, now);

        // ADR 0015 step 2: the preferences (F-70, dietary data among them) go with the personal data.
        if (await preferences.FindAsync(guest.Id, cancellationToken) is { } saved)
        {
            preferences.Remove(saved);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        erasedGuests.MarkErased(guest.Id);
        return Result.Success(true);
    }
}

/// <summary>
/// ADR 0015: the guest themself or an Admin reaches a guest's export and erasure; Staff do not (Staff manage
/// bookings, not a guest's data rights).
/// </summary>
public static class GuestPrivacyAccess
{
    public static bool CanAccess(ICurrentUser user, Guid guestId)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.IsAuthenticated && user.Role switch
        {
            UserRole.Admin => true,
            UserRole.Guest => user.GuestId is { } own && own == guestId,
            _ => false,
        };
    }
}
