namespace RelayGrid.Security.Identity;

/// <summary>
/// Who is calling, as established by the Gateway: the tenant, the authenticated principal (an API key id such as
/// <c>key_…</c>) and the scopes that principal holds. Downstream services take the tenant from here and nowhere else.
/// </summary>
public sealed record InternalIdentity(Guid TenantId, string Principal, IReadOnlyList<string> Scopes, string TenantKind = InternalIdentity.StandardTenant)
{
    public const string StandardTenant = "standard";
    public const string SandboxTenant = "sandbox";

    public bool HasScope(string scope) => Scopes.Contains(scope, StringComparer.Ordinal);

    public bool IsSandbox => string.Equals(TenantKind, SandboxTenant, StringComparison.Ordinal);
}

/// <summary>Names shared by the issuer (Gateway) and verifiers (services).</summary>
public static class InternalIdentityDefaults
{
    /// <summary>Request header carrying the token from the Gateway to a service.</summary>
    public const string HeaderName = "X-RelayGrid-Identity";

    public const string Issuer = "relaygrid-gateway";

    /// <summary>Only ES256 (ECDSA P-256 with SHA-256) is accepted; a compromised service holds only the public key.</summary>
    public const string Algorithm = "ES256";

    public const string TenantIdClaim = "tenant_id";
    public const string TenantKindClaim = "tenant_kind";
    public const string ScopeClaim = "scope";

    /// <summary>Environment variable holding the Gateway's private key (base64 of a PKCS#8 PEM), written to .env by scripts/setup/init-env.sh.</summary>
    public const string PrivateKeyVariable = "RG_IDENTITY_PRIVATE_KEY";

    /// <summary>Environment variable holding the matching public key (base64 of an SPKI PEM).</summary>
    public const string PublicKeyVariable = "RG_IDENTITY_PUBLIC_KEY";
}
