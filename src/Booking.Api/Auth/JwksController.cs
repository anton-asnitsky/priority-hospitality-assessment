using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Booking.Api.Auth;

/// <summary>
/// <c>GET /.well-known/jwks.json</c> (ADR 0014, F-50): the public ES256 key that token validators (the gateway) use.
/// Internal: the gateway never routes <c>/.well-known/*</c> and nginx proxies <c>/api/</c> only. It holds no secret.
/// </summary>
[ApiController]
[Route(".well-known")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class JwksController(JwtSigningKey signingKey) : ControllerBase
{
    [HttpGet("jwks.json")]
    [AllowAnonymous]
    public IActionResult Get()
    {
        // Validators cache it; a new key (restart) is picked up when a token names an unknown kid.
        Response.Headers.CacheControl = "public, max-age=300";
        var jwk = signingKey.PublicJwk;
        return new JsonResult(new
        {
            keys = new[]
            {
                new { kty = jwk.Kty, crv = jwk.Crv, x = jwk.X, y = jwk.Y, kid = jwk.Kid, use = jwk.Use, alg = jwk.Alg },
            },
        })
        {
            ContentType = "application/json",
        };
    }
}
