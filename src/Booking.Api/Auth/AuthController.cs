using System.ComponentModel.DataAnnotations;
using Booking.Api.Errors;
using Booking.Application.Guests;
using Booking.Application.Security;
using Booking.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Booking.Api.Auth;

/// <summary><c>POST /api/auth/token</c> (A-05, ADR 0014): demo credentials in, bearer token out.</summary>
[ApiController]
[Route("api/auth")]
[AllowAnonymous]
public sealed class AuthController : ControllerBase
{
    /// <summary>One generic answer for unknown user and wrong password (no user enumeration).</summary>
    public static readonly DomainError InvalidCredentials = DomainError.Unauthorized("invalid_credentials", "Invalid credentials");

    [HttpPost("token")]
    [EnableRateLimiting(AuthSetup.TokenRateLimitPolicy)]
    [Consumes("application/json")]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> IssueToken(
        [FromBody] TokenRequest request,
        [FromServices] TokenIssuer issuer,
        [FromServices] UsernameRateLimiter usernameLimiter,
        [FromServices] IErasedGuests erasedGuests,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(erasedGuests);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(usernameLimiter);

        Response.Headers.CacheControl = "no-store";
        if (!usernameLimiter.TryAcquire(issuer.RateLimitPartition(request.Username), out var retryAfter))
        {
            return AuthSetup.TooManyRequests(HttpContext, retryAfter);
        }

        var token = issuer.Issue(request.Username, request.Password);
        // F-62 (ADR 0015 step 4): an erased guest's demo login is disabled, with the same answer as a wrong password.
        if (token is null || (token.GuestId is { } guestId && await erasedGuests.IsErasedAsync(guestId, cancellationToken)))
        {
            return this.Problem(InvalidCredentials);
        }

        return Ok(new TokenResponse(token.AccessToken, "Bearer", token.ExpiresIn, token.Role, token.GuestId));
    }
}

public sealed record TokenRequest(
    [Required, StringLength(64, MinimumLength = 1)] string Username,
    [Required, StringLength(128, MinimumLength = 1)] string Password);

public sealed record TokenResponse(string AccessToken, string TokenType, int ExpiresIn, UserRole Role, Guid? GuestId);
