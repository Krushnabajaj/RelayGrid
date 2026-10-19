namespace RelayGrid.WebhookService.Domain;

/// <summary>A tenant-owned URL that receives webhooks. Deleting is soft, so delivery history keeps its endpoint.</summary>
public sealed class WebhookEndpoint
{
    public const int DefaultTimeoutMs = 10_000;
    public const int MinTimeoutMs = 1_000;
    public const int MaxTimeoutMs = 30_000;
    public const int MaxDescriptionLength = 500;

    private WebhookEndpoint()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string Url { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public bool Enabled { get; private set; }

    public int TimeoutMs { get; private set; }

    public RetryPolicyName RetryPolicy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    /// <summary>The current signing secret, encrypted (see SecretProtector). Never exposed after creation or rotation.</summary>
    public byte[]? SigningSecretEncrypted { get; private set; }

    /// <summary>The secret before the last rotation; webhooks are signed with both until it expires.</summary>
    public byte[]? PreviousSigningSecretEncrypted { get; private set; }

    public DateTimeOffset? PreviousSecretExpiresAt { get; private set; }

    public void SetSigningSecret(byte[] encrypted)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        SigningSecretEncrypted = encrypted;
    }

    /// <summary>Starts a rotation: the new secret signs immediately and the old one keeps signing for <paramref name="overlap"/>.</summary>
    public void RotateSigningSecret(byte[] newEncrypted, TimeSpan overlap, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(newEncrypted);
        EnsureNotDeleted();
        PreviousSigningSecretEncrypted = SigningSecretEncrypted;
        PreviousSecretExpiresAt = SigningSecretEncrypted is null ? null : DbTime.Truncate(now + overlap);
        SigningSecretEncrypted = newEncrypted;
        UpdatedAt = DbTime.Truncate(now);
    }

    public static WebhookEndpoint Create(Guid tenantId, Uri url, string? description, int timeoutMs, RetryPolicyName retryPolicy, DateTimeOffset now)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("A tenant is required.", nameof(tenantId));
        }

        ArgumentNullException.ThrowIfNull(url);
        EnsureTimeout(timeoutMs);
        now = DbTime.Truncate(now);
        return new WebhookEndpoint
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            Url = url.AbsoluteUri,
            Description = Normalize(description),
            Enabled = true,
            TimeoutMs = timeoutMs,
            RetryPolicy = retryPolicy,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>Applies the supplied changes; <c>null</c> means "leave unchanged". An empty description clears it.</summary>
    public void Update(Uri? url, string? description, bool? enabled, int? timeoutMs, RetryPolicyName? retryPolicy, DateTimeOffset now)
    {
        EnsureNotDeleted();
        if (timeoutMs is { } t)
        {
            EnsureTimeout(t);
            TimeoutMs = t;
        }

        if (url is not null)
        {
            Url = url.AbsoluteUri;
        }

        if (description is not null)
        {
            Description = Normalize(description);
        }

        if (enabled is { } e)
        {
            Enabled = e;
        }

        if (retryPolicy is { } r)
        {
            RetryPolicy = r;
        }

        UpdatedAt = DbTime.Truncate(now);
    }

    public void Delete(DateTimeOffset now)
    {
        if (DeletedAt is not null)
        {
            return;
        }

        now = DbTime.Truncate(now);
        DeletedAt = now;
        Enabled = false;
        UpdatedAt = now;
    }

    private void EnsureNotDeleted()
    {
        if (DeletedAt is not null)
        {
            throw new InvalidOperationException("A deleted endpoint cannot be changed.");
        }
    }

    private static void EnsureTimeout(int timeoutMs)
    {
        if (timeoutMs is < MinTimeoutMs or > MaxTimeoutMs)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMs), timeoutMs, $"Timeout must be between {MinTimeoutMs} and {MaxTimeoutMs} ms.");
        }
    }

    private static string? Normalize(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.Trim();
}
