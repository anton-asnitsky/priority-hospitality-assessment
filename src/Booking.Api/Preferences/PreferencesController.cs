using Booking.Api.Auth;
using Booking.Api.Errors;
using Booking.Application.Abstractions;
using Booking.Application.Preferences;
using Booking.Application.Security;
using Booking.Application.Validation;
using Booking.Domain.Preferences;
using Booking.Domain.Rooms;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Booking.Api.Preferences;

/// <summary>
/// F-70 (B-08): a guest's room and dietary preferences, the preferences module of Booking (services.md 6.6). The guest
/// reads and writes their own; Staff (for a guest with a booking) and Admins read. Answers are never cached: dietary
/// restrictions are special-category data (T-20), and neither the body nor the values are logged.
/// </summary>
[ApiController]
[Route("api/guests/{id:guid}/preferences")]
[Authorize(Policy = AuthPolicies.GuestOrAbove)]
[EnableRateLimiting(AuthSetup.GuestPreferencesRateLimitPolicy)]
public sealed partial class PreferencesController(ILogger<PreferencesController> logger) : ControllerBase
{
    /// <summary><c>GET /api/guests/{id}/preferences</c>: the saved preferences, or empty ones when none are saved.</summary>
    [HttpGet]
    [ProducesResponseType<GuestPreferencesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(
        Guid id,
        [FromServices] IQueryHandler<GetGuestPreferences, GuestPreferencesDto> getPreferences,
        [FromServices] ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getPreferences);
        ArgumentNullException.ThrowIfNull(currentUser);

        Response.Headers.CacheControl = "no-store";
        var result = await getPreferences.HandleAsync(new GetGuestPreferences(id), cancellationToken);
        if (currentUser.Role is not UserRole.Guest)
        {
            // Security review: who read a guest's special-category data, never the values.
            LogRead(logger, currentUser.UserId, currentUser.Role, id, result.IsSuccess);
        }

        return result.IsSuccess ? Ok(result.Value) : this.Problem(result.Error);
    }

    /// <summary>
    /// <c>PUT /api/guests/{id}/preferences</c>: replaces every preference; absent fields clear them. Dietary
    /// restrictions need <c>dietaryConsent: true</c> (400 <c>consent_required</c>). The guest themself only.
    /// </summary>
    [HttpPut]
    [Consumes("application/json")]
    [ProducesResponseType<GuestPreferencesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Put(
        Guid id,
        [FromBody] UpdateGuestPreferencesRequest request,
        [FromServices] ICommandHandler<UpdateGuestPreferences, GuestPreferencesDto> updatePreferences,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(updatePreferences);

        Response.Headers.CacheControl = "no-store";
        var errors = new List<FieldError>();
        var roomType = Parse<RoomType>(request.RoomType, "roomType", errors);
        var floor = Parse<FloorPreference>(request.Floor, "floor", errors);
        var bedType = Parse<BedType>(request.BedType, "bedType", errors);
        // A longer list than the codes can only repeat them: refused before parsing (security review).
        if (request.DietaryRestrictions is { Count: var count } && count > GuestPreferences.MaxDietaryRestrictions)
        {
            return this.Problem(new ValidationError([new FieldError("dietaryRestrictions", "invalid_value", "Give each dietary code once.")]));
        }

        var dietary = new List<DietaryRestriction>();
        foreach (var code in request.DietaryRestrictions ?? [])
        {
            if (Parse<DietaryRestriction>(code, "dietaryRestrictions", errors) is { } parsed)
            {
                dietary.Add(parsed);
            }
            else if (code is null)
            {
                errors.Add(new FieldError("dietaryRestrictions", "invalid_value", "Unknown dietary code."));
            }
        }

        if (errors.Count > 0)
        {
            return this.Problem(new ValidationError(errors.DistinctBy(e => (e.Field, e.Code)).ToList()));
        }

        var result = await updatePreferences.HandleAsync(
            new UpdateGuestPreferences(id, roomType, floor, bedType, dietary, request.DietaryConsent ?? false), cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : this.Problem(result.Error);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Security: preferences of guest {GuestId} read by user {ActorId} ({ActorRole}), allowed {Allowed}")]
    private static partial void LogRead(ILogger logger, Guid? actorId, UserRole? actorRole, Guid guestId, bool allowed);

    /// <summary>Names only (as in the bookings filter): <c>Enum.TryParse</c> would also accept numbers such as "7".</summary>
    private static TEnum? Parse<TEnum>(string? value, string field, List<FieldError> errors)
        where TEnum : struct, Enum
    {
        if (value is null)
        {
            return null;
        }

        if (Enum.GetNames<TEnum>().FirstOrDefault(name => string.Equals(name, value, StringComparison.OrdinalIgnoreCase)) is { } match)
        {
            return Enum.Parse<TEnum>(match);
        }

        errors.Add(new FieldError(field, "invalid_value", $"Use one of: {string.Join(", ", Enum.GetNames<TEnum>())}."));
        return null;
    }
}

/// <summary>Body of <c>PUT /api/guests/{id}/preferences</c> (OpenAPI <c>UpdateGuestPreferencesRequest</c>).</summary>
public sealed record UpdateGuestPreferencesRequest(
    string? RoomType,
    string? Floor,
    string? BedType,
    IReadOnlyList<string?>? DietaryRestrictions,
    bool? DietaryConsent);
