using RelayGrid.Outbound;

namespace RelayGrid.FailureSimulator.Domain;

/// <summary>
/// A tenant-owned receiver with a fixed behaviour. Scenarios are immutable (create, read, delete) and expire after
/// <see cref="Lifetime"/>, together with everything they received.
/// </summary>
public sealed class Scenario
{
    public const int MaxNameLength = 100;
    public const int MaxActivePerTenant = 100;
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    private Scenario()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public ScenarioMode Mode { get; private set; }

    public ScenarioParameters Params { get; private set; } = new();

    /// <summary>The Standard Webhooks secret (<c>whsec_…</c>) used to verify incoming signatures; null when not verifying.</summary>
    public string? SigningSecret { get; private set; }

    public bool VerifySignature { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>
    /// Requests that reached the mode decision. Incremented atomically in SQL (never through EF change tracking);
    /// requests rejected for a bad signature do not count, so they can't use up a fail_first_n budget.
    /// </summary>
    public int ReceivedCount { get; private set; }

    public static Scenario Create(Guid tenantId, string name, ScenarioMode mode, ScenarioParameters parameters, bool verifySignature, string? signingSecret, DateTimeOffset now)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("A tenant is required.", nameof(tenantId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(parameters);
        if (verifySignature && !StandardWebhooks.IsValidSecret(signingSecret))
        {
            throw new ArgumentException("A valid whsec_ secret is required to verify signatures.", nameof(signingSecret));
        }

        now = DbTime.Truncate(now);
        return new Scenario
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            Name = name.Trim(),
            Mode = mode,
            Params = parameters,
            VerifySignature = verifySignature,
            SigningSecret = verifySignature ? signingSecret : null,
            CreatedAt = now,
            ExpiresAt = now + Lifetime,
        };
    }

    public bool IsExpired(DateTimeOffset now) => ExpiresAt <= now;
}
