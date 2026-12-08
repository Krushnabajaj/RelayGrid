namespace RelayGrid.Policy.Domain;

/// <summary>Append-only record of security-relevant changes. <see cref="Details"/> never contains secrets.</summary>
public sealed class AuditEntry
{
    private AuditEntry()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>No foreign key: audit rows outlive the rows they describe.</summary>
    public Guid TenantId { get; private set; }

    /// <summary>Who did it: <c>key_…</c>, <c>anonymous</c> (sandbox creation) or <c>system:…</c>/<c>cli</c>.</summary>
    public string Actor { get; private set; } = string.Empty;

    public string Action { get; private set; } = string.Empty;

    public string TargetType { get; private set; } = string.Empty;

    public string TargetId { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>Pseudonymised client address (truncated SHA-256), never the address itself.</summary>
    public string? IpHash { get; private set; }

    /// <summary>JSON object with non-secret context (jsonb).</summary>
    public string? Details { get; private set; }

    public static AuditEntry Create(Guid tenantId, AuditContext context, string action, string targetType, string targetId, DateTimeOffset now, string? detailsJson = null) => new()
    {
        // Strictly increasing, so entries written by one operation keep their order in "newest first" listings.
        Id = MonotonicUuid.NextV7(now),
        TenantId = tenantId,
        Actor = context.Actor,
        Action = action,
        TargetType = targetType,
        TargetId = targetId,
        OccurredAt = now,
        IpHash = context.IpHash,
        Details = detailsJson,
    };
}

/// <summary>Who performed an audited action and from where.</summary>
public sealed record AuditContext(string Actor, string? IpHash)
{
    public static AuditContext Cli { get; } = new("cli", null);

    public static AuditContext System(string job) => new($"system:{job}", null);
}

public static class AuditActions
{
    public const string TenantCreated = "tenant.created";
    public const string SandboxCreated = "sandbox.created";
    public const string KeyCreated = "api_key.created";
    public const string KeyRotated = "api_key.rotated";
    public const string KeyRevoked = "api_key.revoked";
    public const string PolicyCreated = "policy.created";
    public const string PolicyUpdated = "policy.updated";
}
