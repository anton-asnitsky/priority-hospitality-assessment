using Booking.Api.Auth;
using Booking.Api.Errors;
using Booking.Application.Abstractions;
using Booking.Application.Guests;
using Booking.Application.Rooms;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Booking.Api.Internal;

/// <summary>
/// <c>/internal/*</c> (ADR 0014 section 6, <c>docs/api/booking-internal.yaml</c>): service-to-service endpoints on the
/// internal network. Never routed by the gateway (allow-list) and not part of the public <c>openapi.yaml</c>.
/// </summary>
[ApiController]
[Route("internal")]
public sealed partial class InternalController(ILogger<InternalController> logger) : ControllerBase
{
    /// <summary>
    /// <c>POST /internal/auth/token</c>: OAuth 2.0 client credentials (RFC 6749 section 4.4), form-encoded; errors in the
    /// RFC's JSON shape (<c>invalid_client</c> 401, <c>invalid_scope</c> / <c>invalid_request</c> /
    /// <c>unsupported_grant_type</c> 400).
    /// </summary>
    [HttpPost("auth/token")]
    [AllowAnonymous]
    [EnableRateLimiting(ServiceAuthSetup.TokenRateLimitPolicy)]
    [Consumes("application/x-www-form-urlencoded")]
    [ProducesResponseType<ServiceTokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<OAuthError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<OAuthError>(StatusCodes.Status401Unauthorized)]
    public IActionResult Token(
        [FromForm] ServiceTokenRequest request,
        [FromServices] ServiceTokenIssuer issuer,
        [FromServices] IOptions<ServiceAuthOptions> options)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(options);
        Response.Headers.CacheControl = "no-store";

        if (!string.Equals(request.GrantType, "client_credentials", StringComparison.Ordinal))
        {
            return BadRequest(new OAuthError(string.IsNullOrEmpty(request.GrantType) ? "invalid_request" : "unsupported_grant_type"));
        }

        if (string.IsNullOrEmpty(request.ClientId) || string.IsNullOrEmpty(request.ClientSecret)
            || request.ClientId.Length > 64 || request.ClientSecret.Length > 256 || request.Scope?.Length > 256)
        {
            return BadRequest(new OAuthError("invalid_request"));
        }

        var scopes = (request.Scope ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var token = issuer.Issue(request.ClientId, request.ClientSecret, scopes, out var error);
        if (token is null)
        {
            // A configured client id is not secret; an unknown one may be a typo'd secret, so it is never logged.
            var client = options.Value.Clients.ContainsKey(request.ClientId) ? request.ClientId : "(unknown)";
            LogTokenRefused(logger, error!, client, AuthSetup.ClientHash(HttpContext.Items[AuthSetup.PartitionItem] as string ?? "unknown"));
            return error == "invalid_client"
                ? Unauthorized(new OAuthError(error))
                : BadRequest(new OAuthError(error!));
        }

        return Ok(new ServiceTokenResponse(token.AccessToken, "Bearer", token.ExpiresIn, token.Scope));
    }

    /// <summary>
    /// <c>GET /internal/guests/{id}/contact</c>: e-mail and first name for a notification (scope <c>guests.contact</c>).
    /// 410 <c>guest_erased</c> for an erased guest (F-62): the worker skips the e-mail.
    /// </summary>
    [HttpGet("guests/{id:guid}/contact")]
    [Authorize(Policy = ServiceAuthSetup.GuestsContactPolicy)]
    [EnableRateLimiting(ServiceAuthSetup.ClientRateLimitPolicy)]
    [ProducesResponseType<GuestContactDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status410Gone)]
    public async Task<IActionResult> GuestContact(
        Guid id,
        [FromServices] IQueryHandler<GetGuestContact, GuestContactDto> getContact,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getContact);
        Response.Headers.CacheControl = "no-store";
        var result = await getContact.HandleAsync(new GetGuestContact(id), cancellationToken);
        // Access to personal data is a security event (T-51): who read whose contact, never the contact itself.
        LogContactRead(logger, User.FindFirst(ServiceClaims.ClientId)?.Value ?? "?", id, result.IsSuccess);
        return result.IsSuccess ? Ok(result.Value) : this.Problem(result.Error);
    }

    /// <summary>
    /// <c>GET /internal/rooms</c>: every room with hotel, number, type and status (scope <c>rooms.read</c>), so Pricing can
    /// bootstrap its inventory before following <c>RoomInventoryChanged</c>. Analytics gets <c>rooms.read</c> only with F-68.
    /// No paging: one hotel has a few dozen rooms; add paging when multi-property inventory (M7) grows past that.
    /// </summary>
    [HttpGet("rooms")]
    [Authorize(Policy = ServiceAuthSetup.RoomsReadPolicy)]
    [EnableRateLimiting(ServiceAuthSetup.ClientRateLimitPolicy)]
    [ProducesResponseType<RoomInventoryDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Rooms(
        [FromServices] IQueryHandler<ListRoomInventory, RoomInventoryDto> listRooms,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listRooms);
        Response.Headers.CacheControl = "no-store";
        var result = await listRooms.HandleAsync(new ListRoomInventory(), cancellationToken);
        LogRoomsRead(logger, User.FindFirst(ServiceClaims.ClientId)?.Value ?? "?", result.IsSuccess ? result.Value.Rooms.Count : 0);
        return result.IsSuccess ? Ok(result.Value) : this.Problem(result.Error);
    }

    [LoggerMessage(EventId = 5221, Level = LogLevel.Warning, Message = "Service token refused: {Error} for client {ClientId} from {Partition}")]
    private static partial void LogTokenRefused(ILogger logger, string error, string clientId, string partition);

    [LoggerMessage(EventId = 5223, Level = LogLevel.Information, Message = "Room inventory ({Count} rooms) read by service client {ClientId}")]
    private static partial void LogRoomsRead(ILogger logger, string clientId, int count);

    [LoggerMessage(EventId = 5222, Level = LogLevel.Information, Message = "Contact of guest {GuestId} read by service client {ClientId} (found: {Found})")]
    private static partial void LogContactRead(ILogger logger, string clientId, Guid guestId, bool found);
}

/// <summary>RFC 6749 section 4.4.2 form fields.</summary>
public sealed class ServiceTokenRequest
{
    [FromForm(Name = "grant_type")]
    public string? GrantType { get; set; }

    [FromForm(Name = "client_id")]
    public string? ClientId { get; set; }

    [FromForm(Name = "client_secret")]
    public string? ClientSecret { get; set; }

    [FromForm(Name = "scope")]
    public string? Scope { get; set; }
}

/// <summary>RFC 6749 section 5.1, snake_case on the wire.</summary>
public sealed record ServiceTokenResponse(
    [property: System.Text.Json.Serialization.JsonPropertyName("access_token")] string AccessToken,
    [property: System.Text.Json.Serialization.JsonPropertyName("token_type")] string TokenType,
    [property: System.Text.Json.Serialization.JsonPropertyName("expires_in")] int ExpiresIn,
    [property: System.Text.Json.Serialization.JsonPropertyName("scope")] string Scope);

/// <summary>RFC 6749 section 5.2.</summary>
public sealed record OAuthError([property: System.Text.Json.Serialization.JsonPropertyName("error")] string Error);
