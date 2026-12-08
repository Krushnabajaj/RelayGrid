using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace RelayGrid.Security.Identity;

/// <summary>
/// Mints the short-lived internal identity token (a JWT signed with ES256) that the Gateway forwards to a service in
/// <see cref="InternalIdentityDefaults.HeaderName"/>. <c>aud</c> names the target service, so a token captured on its way
/// to one service is useless against another.
/// </summary>
public sealed class InternalIdentityIssuer
{
    private readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = false };
    private readonly SigningCredentials _credentials;
    private readonly InternalIdentityOptions _options;
    private readonly TimeProvider _clock;

    public InternalIdentityIssuer(ECDsaSecurityKey privateKey, InternalIdentityOptions options, TimeProvider clock)
    {
        if (!HasPrivateKey(privateKey))
        {
            throw new InvalidOperationException("The internal identity issuer needs the private key, not the public key.");
        }

        _credentials = new SigningCredentials(privateKey, SecurityAlgorithms.EcdsaSha256);
        _options = options;
        _clock = clock;
    }

    public string Issue(InternalIdentity identity, string audience)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        var now = _clock.GetUtcNow().UtcDateTime;
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + _options.Lifetime,
            SigningCredentials = _credentials,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = identity.Principal,
                [JwtRegisteredClaimNames.Jti] = Guid.CreateVersion7().ToString("N"),
                [InternalIdentityDefaults.TenantIdClaim] = identity.TenantId.ToString(),
                [InternalIdentityDefaults.TenantKindClaim] = identity.TenantKind,
                // Space-separated, as in OAuth 2.0 (RFC 8693 §4.2).
                [InternalIdentityDefaults.ScopeClaim] = string.Join(' ', identity.Scopes),
            },
        });
    }

    private static bool HasPrivateKey(ECDsaSecurityKey key)
    {
        try
        {
            return key.ECDsa.ExportParameters(includePrivateParameters: true).D is { Length: > 0 };
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return false;
        }
    }
}
