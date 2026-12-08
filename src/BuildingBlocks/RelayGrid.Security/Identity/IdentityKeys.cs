using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace RelayGrid.Security.Identity;

/// <summary>Loads the ECDSA P-256 keys used for internal identity tokens from PEM text or base64-encoded PEM.</summary>
public static class IdentityKeys
{
    public static ECDsaSecurityKey LoadPrivate(string pemOrBase64) => Load(pemOrBase64, "private");

    public static ECDsaSecurityKey LoadPublic(string pemOrBase64) => Load(pemOrBase64, "public");

    /// <summary>Generates a fresh key pair as PEM (PKCS#8 private, SPKI public). Used by tests and the Development fallback.</summary>
    public static (string PrivatePem, string PublicPem) Generate()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportPkcs8PrivateKeyPem(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    private static ECDsaSecurityKey Load(string pemOrBase64, string kind)
    {
        if (string.IsNullOrWhiteSpace(pemOrBase64))
        {
            throw new InvalidOperationException($"The internal identity {kind} key is not configured.");
        }

        var pem = pemOrBase64.Contains("-----BEGIN", StringComparison.Ordinal) ? pemOrBase64 : DecodeBase64(pemOrBase64, kind);
        var ecdsa = ECDsa.Create();
        try
        {
            ecdsa.ImportFromPem(pem);
        }
        catch (ArgumentException e)
        {
            ecdsa.Dispose();
            throw new InvalidOperationException($"The internal identity {kind} key is not a valid PEM-encoded EC key.", e);
        }

        if (ecdsa.KeySize != 256)
        {
            ecdsa.Dispose();
            throw new InvalidOperationException($"The internal identity {kind} key must be ECDSA P-256 (got a {ecdsa.KeySize}-bit key).");
        }

        // The key id is a thumbprint of the public key, so a future key rotation can carry two keys side by side.
        var publicKey = ecdsa.ExportSubjectPublicKeyInfo();
        var keyId = Convert.ToHexStringLower(SHA256.HashData(publicKey))[..16];
        return new ECDsaSecurityKey(ecdsa) { KeyId = keyId };
    }

    private static string DecodeBase64(string value, string kind)
    {
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(value.Trim()));
        }
        catch (FormatException e)
        {
            throw new InvalidOperationException($"The internal identity {kind} key must be PEM text or base64 of PEM text.", e);
        }
    }
}
