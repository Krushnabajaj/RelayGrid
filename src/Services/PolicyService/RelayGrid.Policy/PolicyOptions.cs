using RelayGrid.Policy.Domain;

namespace RelayGrid.Policy;

/// <summary>Configuration section <c>Policy</c>.</summary>
public sealed class PolicyOptions
{
    public const string Section = "Policy";

    /// <summary>The only destination sandbox tenants may register (ADR-0009). Development: http://localhost:5103.</summary>
    public string SimulatorBaseUrl { get; set; } = string.Empty;

    public TimeSpan SandboxLifetime { get; set; } = TimeSpan.FromHours(24);

    /// <summary>How long a rotated key keeps working after its replacement is issued (ADR-0008).</summary>
    public TimeSpan KeyRotationOverlap { get; set; } = TimeSpan.FromHours(24);

    /// <summary>How long a verified key is cached per Gateway instance. Capped at 30 s (ARCHITECTURE §13).</summary>
    public TimeSpan AuthCacheTtl { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan SandboxCleanupInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Active (unrevoked, unexpired) keys a tenant may hold; bounds abuse of the public sandbox.</summary>
    public int MaxActiveKeysPerTenant { get; set; } = 20;

    public PolicyDefaults Standard { get; set; } = new() { RateLimitPerSec = 50, Burst = 100, DailyEventQuota = 100_000, MaxPayloadBytes = 256 * 1024 };

    /// <summary>Deliberately low: the public demo must not be useful as a traffic generator.</summary>
    public PolicyDefaults Sandbox { get; set; } = new() { RateLimitPerSec = 2, Burst = 20, DailyEventQuota = 500, MaxPayloadBytes = 64 * 1024 };

    public static readonly TimeSpan MaxAuthCacheTtl = TimeSpan.FromSeconds(30);

    public TimeSpan EffectiveAuthCacheTtl => AuthCacheTtl > MaxAuthCacheTtl || AuthCacheTtl <= TimeSpan.Zero ? MaxAuthCacheTtl : AuthCacheTtl;

    public PolicyDefaults DefaultsFor(TenantKind kind) => kind == TenantKind.Sandbox ? Sandbox : Standard;
}

public sealed class PolicyDefaults
{
    public double RateLimitPerSec { get; set; }

    public int Burst { get; set; }

    public int DailyEventQuota { get; set; }

    public int MaxPayloadBytes { get; set; }
}
