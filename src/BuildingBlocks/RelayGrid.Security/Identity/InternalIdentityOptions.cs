namespace RelayGrid.Security.Identity;

/// <summary>Configuration section <c>InternalIdentity</c>.</summary>
public sealed class InternalIdentityOptions
{
    public const string Section = "InternalIdentity";

    /// <summary>
    /// Gateway only. ECDSA P-256 private key as PEM, or base64 of the PEM. When empty, <c>RG_IDENTITY_PRIVATE_KEY</c> is used.
    /// </summary>
    public string PrivateKey { get; set; } = string.Empty;

    /// <summary>Services only. ECDSA P-256 public key as PEM, or base64 of the PEM. When empty, <c>RG_IDENTITY_PUBLIC_KEY</c> is used.</summary>
    public string PublicKey { get; set; } = string.Empty;

    public string Issuer { get; set; } = InternalIdentityDefaults.Issuer;

    /// <summary>How long an issued token is valid. Short, because a token is minted for every forwarded request.</summary>
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Tolerated clock difference between the Gateway and a service when checking nbf/exp.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Services only: the audience this service accepts, e.g. <c>webhook-service</c>.</summary>
    public string Audience { get; set; } = string.Empty;
}
