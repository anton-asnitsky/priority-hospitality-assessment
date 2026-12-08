using Booking.Application.Abstractions;
using Booking.Application.Guests;
using Booking.Application.Security;
using Booking.Domain.Common;
using Booking.Domain.Preferences;
using Booking.Domain.Rooms;
using FluentValidation;

namespace Booking.Application.Preferences;

/// <summary>
/// F-70 (B-08): <c>PUT /api/guests/{id}/preferences</c> replaces the guest's preferences. Only the guest themself
/// writes them (ADR 0014); Staff and Admins read. Dietary restrictions need <see cref="DietaryConsent"/>.
/// </summary>
public sealed record UpdateGuestPreferences(
    Guid GuestId,
    RoomType? RoomType,
    FloorPreference? Floor,
    BedType? BedType,
    IReadOnlyList<DietaryRestriction> DietaryRestrictions,
    bool DietaryConsent);

/// <summary>Write port of the preferences module (ADR 0003: repositories only for aggregates).</summary>
public interface IGuestPreferencesRepository
{
    /// <summary>
    /// Opens the change's transaction holding the guest's lock (the one erasure and new bookings take), so a save
    /// cannot interleave with an erasure and bring preferences back after it.
    /// </summary>
    Task<IGuestLockScope> BeginChangeAsync(Guid guestId, CancellationToken cancellationToken);

    /// <summary>The guest's preferences, tracked for changes; null when none are saved.</summary>
    Task<GuestPreferences?> FindAsync(Guid guestId, CancellationToken cancellationToken);

    void Add(GuestPreferences preferences);

    void Remove(GuestPreferences preferences);
}

/// <summary>A transaction holding a guest's lock; disposing without <see cref="CommitAsync"/> rolls it back.</summary>
public interface IGuestLockScope : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

internal sealed class UpdateGuestPreferencesValidator : AbstractValidator<UpdateGuestPreferences>
{
    public UpdateGuestPreferencesValidator()
    {
        RuleFor(c => c.RoomType).IsInEnum().WithErrorCode("invalid_value").WithMessage("Unknown room type.");
        RuleFor(c => c.Floor).IsInEnum().WithErrorCode("invalid_value").WithMessage("Unknown floor preference.");
        RuleFor(c => c.BedType).IsInEnum().WithErrorCode("invalid_value").WithMessage("Unknown bed type.");
        RuleFor(c => c.DietaryRestrictions).NotNull().WithErrorCode("invalid_value").WithMessage("Give a list of dietary codes.");
        RuleFor(c => c.DietaryRestrictions.Count).LessThanOrEqualTo(GuestPreferences.MaxDietaryRestrictions)
            .OverridePropertyName(nameof(UpdateGuestPreferences.DietaryRestrictions))
            .WithErrorCode("invalid_value").WithMessage("Give each dietary code once.")
            .When(c => c.DietaryRestrictions is not null);
        RuleForEach(c => c.DietaryRestrictions).IsInEnum().WithErrorCode("invalid_value").WithMessage("Unknown dietary code.");
        RuleFor(c => c.DietaryRestrictions)
            .Must(list => list.Count == list.Distinct().Count()).WithErrorCode("invalid_value").WithMessage("Give each dietary code once.")
            .When(c => c.DietaryRestrictions is not null);
        RuleFor(c => c.DietaryConsent).Equal(true).WithErrorCode(PreferencesErrors.ConsentRequiredCode)
            .WithMessage("Confirm that we may keep your dietary restrictions.")
            .When(c => c.DietaryRestrictions is { Count: > 0 });
    }
}

internal sealed class UpdateGuestPreferencesHandler(
    ICurrentUser currentUser,
    IGuestRepository guests,
    IGuestPreferencesRepository preferences,
    IUnitOfWork unitOfWork,
    IHotelClock clock) : ICommandHandler<UpdateGuestPreferences, GuestPreferencesDto>
{
    public async Task<Result<GuestPreferencesDto>> HandleAsync(UpdateGuestPreferences command, CancellationToken cancellationToken)
    {
        // Only the guest themself writes their preferences (ADR 0014); 403 before any lookup.
        if (!currentUser.IsAuthenticated || currentUser.Role != UserRole.Guest || currentUser.GuestId != command.GuestId)
        {
            return Result.Failure<GuestPreferencesDto>(GuestErrors.Forbidden);
        }

        await using var scope = await preferences.BeginChangeAsync(command.GuestId, cancellationToken);
        var guest = await guests.FindAsync(command.GuestId, cancellationToken);
        if (guest is null)
        {
            return Result.Failure<GuestPreferencesDto>(GuestErrors.GuestNotFound);
        }

        if (guest.IsErased)
        {
            return Result.Failure<GuestPreferencesDto>(GuestErrors.GuestErased);
        }

        var existing = await preferences.FindAsync(command.GuestId, cancellationToken);
        var current = existing ?? GuestPreferences.Create(command.GuestId);
        current.Replace(
            command.RoomType, command.Floor, command.BedType, command.DietaryRestrictions, command.DietaryConsent,
            clock.UtcNow.ToUniversalTime());

        // Nothing set: no row (data minimisation), and the answer is the empty preferences.
        if (current.IsEmpty)
        {
            if (existing is not null)
            {
                preferences.Remove(existing);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return Result.Success(GuestPreferencesDto.Empty(command.GuestId));
        }

        if (existing is null)
        {
            preferences.Add(current);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return Result.Success(GuestPreferencesDto.From(current));
    }
}
