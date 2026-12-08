using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace RelayGrid.Security.Identity;

/// <summary>Outcome of checking an internal identity token. <see cref="Error"/> is safe to log; it never contains the token.</summary>
public sealed record IdentityVerification(InternalIdentity? Identity, string? Error)
{
    public bool IsValid => Identity is not null;

    public static IdentityVerification Failed(string error) => new(null, error);
}

/// <summary>
/// Verifies internal identity tokens in a downstream service. It accepts only ES256 tokens signed by the configured
/// Gateway key, issued by <see cref="InternalIdentityOptions.Issuer"/>, addressed to this service's audience, and
/// within their lifetime (checked against the injected <see cref="TimeProvider"/> plus a small clock skew).
/// </summary>
public sealed class InternalIdentityVerifier
{
    private readonly JsonWebTokenHandler _handler = new();
    private readonly TokenValidationParameters _parameters;

    public InternalIdentityVerifier(ECDsaSecurityKey publicKey, InternalIdentityOptions options, TimeProvider clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Audience);
        var skew = options.ClockSkew;
        _parameters = new TokenValidationParameters
        {
            ValidIssuer = options.Issuer,
            ValidAudience = options.Audience,
            IssuerSigningKey = publicKey,
            ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            RequireAudience = true,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ClockSkew = skew,
            // Replaces the library's DateTime.UtcNow check so expiry is testable and follows the host's TimeProvider.
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                var now = clock.GetUtcNow().UtcDateTime;
                return expires is { } exp && now < exp + skew && (notBefore is not { } nbf || now >= nbf - skew);
            },
        };
    }

    public async Task<IdentityVerification> VerifyAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return IdentityVerification.Failed("missing");
        }

        var result = await _handler.ValidateTokenAsync(token, _parameters);
        if (!result.IsValid)
        {
            return IdentityVerification.Failed(Describe(result.Exception));
        }

        var claims = result.Claims;
        if (!claims.TryGetValue(JwtRegisteredClaimNames.Sub, out var sub) || sub is not string principal || principal.Length == 0
            || !claims.TryGetValue(InternalIdentityDefaults.TenantIdClaim, out var tid) || !Guid.TryParse(tid as string, out var tenantId) || tenantId == Guid.Empty)
        {
            return IdentityVerification.Failed("missing_claims");
        }

        var scopes = claims.TryGetValue(InternalIdentityDefaults.ScopeClaim, out var s) && s is string scopeList
            ? scopeList.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            : [];
        var kind = claims.TryGetValue(InternalIdentityDefaults.TenantKindClaim, out var k) && k is string kindValue
            ? kindValue
            : InternalIdentity.StandardTenant;
        return new IdentityVerification(new InternalIdentity(tenantId, principal, scopes, kind), null);
    }

    private static string Describe(Exception? exception) => exception switch
    {
        SecurityTokenInvalidLifetimeException or SecurityTokenExpiredException or SecurityTokenNotYetValidException => "expired_or_not_yet_valid",
        SecurityTokenInvalidAudienceException => "wrong_audience",
        SecurityTokenInvalidIssuerException => "wrong_issuer",
        SecurityTokenSignatureKeyNotFoundException or SecurityTokenInvalidSignatureException => "bad_signature",
        SecurityTokenInvalidAlgorithmException => "wrong_algorithm",
        SecurityTokenMalformedException => "malformed",
        null => "invalid",
        _ => "invalid",
    };
}
