using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Booking.Api.Auth;

/// <summary>
/// The issuer's ES256 key (ADR 0014, from M5): loaded from <c>Jwt:SigningKey</c> (PEM) or generated per process.
/// The private half signs tokens here only; the public half is published as a JWKS for the gateway.
/// </summary>
public sealed class JwtSigningKey : IDisposable
{
    private readonly ECDsa _key;

    public JwtSigningKey(IOptions<JwtOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var jwt = options.Value;
        _key = string.IsNullOrWhiteSpace(jwt.SigningKey) && jwt.GenerateEphemeralKey
            ? ECDsa.Create(ECCurve.NamedCurves.nistP256)
            : Load(jwt.SigningKey) ?? throw new InvalidOperationException("Jwt:SigningKey is not a valid key.");

        var publicKey = ECDsa.Create(_key.ExportParameters(includePrivateParameters: false));
        // No provider cache: IdentityModel's process-wide cache is keyed by kid and would hand out a provider bound
        // to a disposed ECDsa once another host in the same process (tests, a key reload) used the same key.
        var publicSecurityKey = new ECDsaSecurityKey(publicKey) { CryptoProviderFactory = Uncached() };
        // RFC 7638 thumbprint: a stable key id that changes when the key does.
        var kid = Base64UrlEncoder.Encode(publicSecurityKey.ComputeJwkThumbprint());
        publicSecurityKey.KeyId = kid;
        PrivateKey = new ECDsaSecurityKey(_key) { KeyId = kid, CryptoProviderFactory = Uncached() };
        PublicKey = publicSecurityKey;
        var jwk = JsonWebKeyConverter.ConvertFromECDsaSecurityKey(publicSecurityKey);
        jwk.Use = "sig";
        jwk.Alg = SecurityAlgorithms.EcdsaSha256;
        PublicJwk = jwk;
    }

    public ECDsaSecurityKey PrivateKey { get; }

    public ECDsaSecurityKey PublicKey { get; }

    /// <summary>Public parameters only (<c>kty, crv, x, y, kid, use, alg</c>).</summary>
    public JsonWebKey PublicJwk { get; }

    public SigningCredentials SigningCredentials => new(PrivateKey, SecurityAlgorithms.EcdsaSha256);

    /// <summary>A P-256 private key in PEM, or null when the text is anything else (wrong curve, RSA, garbage).</summary>
    public static ECDsa? Load(string pem)
    {
        if (string.IsNullOrWhiteSpace(pem))
        {
            return null;
        }

        var key = ECDsa.Create();
        try
        {
            key.ImportFromPem(pem);
            var parameters = key.ExportParameters(includePrivateParameters: true);
            if (parameters.Curve.Oid.Value == ECCurve.NamedCurves.nistP256.Oid.Value && parameters.D is { Length: > 0 })
            {
                return key;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            // Reported by the options validator.
        }

        key.Dispose();
        return null;
    }

    private static CryptoProviderFactory Uncached() => new() { CacheSignatureProviders = false };

    public void Dispose()
    {
        PublicKey.ECDsa.Dispose();
        _key.Dispose();
    }
}
