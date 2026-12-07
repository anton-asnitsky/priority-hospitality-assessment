using System.Security.Cryptography;

namespace Booking.IntegrationTests.Auth;

/// <summary>Signing keys made at test time (ES256, ADR 0014): no key is ever committed.</summary>
public static class TestKeys
{
    /// <summary>The key <see cref="AuthApiFactory"/> configures, so tests can forge tokens the API accepts.</summary>
    public static readonly string IssuerPem = NewPem(ECCurve.NamedCurves.nistP256);

    public static string NewPem(ECCurve curve)
    {
        using var key = ECDsa.Create(curve);
        return key.ExportPkcs8PrivateKeyPem();
    }

    public static string NewRsaPem()
    {
        using var key = RSA.Create(2048);
        return key.ExportPkcs8PrivateKeyPem();
    }
}
