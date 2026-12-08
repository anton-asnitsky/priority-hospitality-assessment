using Booking.Application.Abstractions;
using Booking.Application.Bookings;
using Booking.Application.Preferences;
using Booking.Application.Security;
using Booking.Domain.Common;

namespace Booking.Application.Guests;

/// <summary>
/// F-62 (B-17, GDPR Art. 15 and 20, ADR 0015): <c>GET /api/guests/{id}/export</c>, everything the service holds about
/// a guest as one versioned JSON document. Self or Admin only.
/// </summary>
public sealed record ExportGuest(Guid GuestId);

/// <summary>
/// Export schema version 1 (ADR 0015). <c>preferences</c> is null when the guest saved none (F-70); <c>loyalty</c> stays
/// null until F-71.
/// </summary>
public sealed record GuestExport(
    string SchemaVersion,
    DateTimeOffset ExportedAt,
    GuestExportProfile Guest,
    IReadOnlyList<BookingDto> Bookings,
    GuestPreferencesDto? Preferences,
    object? Loyalty,
    IReadOnlyList<GuestActivity> Activity)
{
    public const string CurrentSchemaVersion = "1";
}

/// <summary>The guest's own record; after erasure it holds the anonymised values.</summary>
public sealed record GuestExportProfile(Guid Id, string FirstName, string LastName, string Email, string Phone, DateTimeOffset? ErasedAt);

/// <summary>
/// One change to the guest or their bookings, from the event store. Who acted is reported as a role only
/// (<c>Guest</c>, <c>Staff</c>, <c>Admin</c> or <c>System</c>): staff identities are third-party data.
/// </summary>
public sealed record GuestActivity(string Action, string EntityType, string EntityId, DateTimeOffset Timestamp, string ActorRole);

/// <summary>Read port of the export (ADR 0003: queries bypass the repository).</summary>
public interface IGuestExportQuery
{
    Task<GuestExportProfile?> FindGuestAsync(Guid guestId, CancellationToken cancellationToken);

    /// <summary>All the guest's bookings, newest check-in first.</summary>
    Task<IReadOnlyList<BookingDto>> FindBookingsAsync(Guid guestId, CancellationToken cancellationToken);

    /// <summary>The events of the guest's stream and of the given bookings' streams, oldest first.</summary>
    Task<IReadOnlyList<GuestActivity>> FindActivityAsync(Guid guestId, IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken);
}

internal sealed class ExportGuestHandler(
    ICurrentUser currentUser, IGuestExportQuery export, IGuestPreferencesQuery preferences, IHotelClock clock)
    : IQueryHandler<ExportGuest, GuestExport>
{
    public async Task<Result<GuestExport>> HandleAsync(ExportGuest query, CancellationToken cancellationToken)
    {
        if (!GuestPrivacyAccess.CanAccess(currentUser, query.GuestId))
        {
            return Result.Failure<GuestExport>(GuestErrors.Forbidden);
        }

        var guest = await export.FindGuestAsync(query.GuestId, cancellationToken);
        if (guest is null)
        {
            return Result.Failure<GuestExport>(GuestErrors.GuestNotFound);
        }

        var bookings = await export.FindBookingsAsync(guest.Id, cancellationToken);
        var activity = await export.FindActivityAsync(guest.Id, bookings.Select(b => b.Id).ToList(), cancellationToken);
        var saved = await preferences.FindAsync(guest.Id, cancellationToken);
        return Result.Success(new GuestExport(
            GuestExport.CurrentSchemaVersion, clock.UtcNow.ToUniversalTime(), guest, bookings, saved, Loyalty: null, activity));
    }
}
