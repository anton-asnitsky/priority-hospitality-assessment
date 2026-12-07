using System.ComponentModel.DataAnnotations;
using Booking.Application.Security;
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
    [HttpPost("token")]
    [EnableRateLimiting(AuthSetup.TokenRateLimitPolicy)]
    [Consumes("application/json")]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public IActionResult IssueToken(
        [FromBody] TokenRequest request,
        [FromServices] TokenIssuer issuer,
        [FromServices] UsernameRateLimiter usernameLimiter)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(usernameLimiter);

        Response.Headers.CacheControl = "no-store";
        if (!usernameLimiter.TryAcquire(issuer.RateLimitPartition(request.Username), out var retryAfter))
        {
            return AuthSetup.TooManyRequests(HttpContext, retryAfter);
        }

        var token = issuer.Issue(request.Username, request.Password);
        if (token is null)
        {
            // One generic answer for unknown user and wrong password (no user enumeration).
            return Problem(
                type: "https://hotel-booking.example/problems/invalid-credentials",
                title: "Invalid credentials",
                statusCode: StatusCodes.Status401Unauthorized,
                extensions: new Dictionary<string, object?> { ["code"] = "invalid_credentials" });
        }

        return Ok(new TokenResponse(token.AccessToken, "Bearer", token.ExpiresIn, token.Role, token.GuestId));
    }
}

public sealed record TokenRequest(
    [Required, StringLength(64, MinimumLength = 1)] string Username,
    [Required, StringLength(128, MinimumLength = 1)] string Password);

public sealed record TokenResponse(string AccessToken, string TokenType, int ExpiresIn, UserRole Role, Guid? GuestId);
