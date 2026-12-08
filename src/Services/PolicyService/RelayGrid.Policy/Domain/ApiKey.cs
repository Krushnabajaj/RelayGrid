namespace RelayGrid.Policy.Domain;

public sealed class ApiKey
{
    public const int MaxNameLength = 100;

    private ApiKey()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string? Name { get; private set; }

    /// <summary>Public part of the key (12 base32 characters); unique.</summary>
    public string Prefix { get; private set; } = string.Empty;

    /// <summary>SHA-256 of the secret part. The plaintext is never stored.</summary>
    public byte[] SecretHash { get; private set; } = [];

    public string[] Scopes { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Set when the key is rotated (overlap window) or for keys that were created with an expiry.</summary>
    public DateTimeOffset? ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public DateTimeOffset? LastUsedAt { get; private set; }

    /// <summary>The key that replaced this one on rotation.</summary>
    public Guid? ReplacedByKeyId { get; private set; }

    public static ApiKey Create(Guid tenantId, string? name, IEnumerable<string> scopes, GeneratedApiKey generated, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        TenantId = tenantId,
        Name = name,
        Prefix = generated.Prefix,
        SecretHash = generated.SecretHash,
        Scopes = [.. scopes.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
        CreatedAt = now,
    };

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && (ExpiresAt is not { } expires || now < expires);

    /// <summary>Keeps the old key working for <paramref name="overlap"/> so clients can switch without downtime.</summary>
    public void MarkRotated(Guid replacement, DateTimeOffset now, TimeSpan overlap)
    {
        ReplacedByKeyId = replacement;
        var overlapEnd = now + overlap;
        ExpiresAt = ExpiresAt is { } existing && existing < overlapEnd ? existing : overlapEnd;
    }

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}
