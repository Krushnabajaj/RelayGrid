namespace RelayGrid.Policy.Domain;

public enum AllowedDestinations
{
    /// <summary>Any public HTTPS destination that passes the SSRF guard.</summary>
    AnyPublic,

    /// <summary>Only the RelayGrid Simulator (public-demo sandbox tenants, ADR-0009).</summary>
    SimulatorOnly,
}

public sealed class TenantPolicy
{
    private TenantPolicy()
    {
    }

    public Guid TenantId { get; private set; }

    /// <summary>Token-bucket refill rate (requests per second) for the tenant (ADR-0007).</summary>
    public double RateLimitPerSec { get; private set; }

    /// <summary>Token-bucket capacity: the largest burst allowed after a quiet period.</summary>
    public int Burst { get; private set; }

    /// <summary>Events accepted per UTC day through <c>POST /v1/events</c>.</summary>
    public int DailyEventQuota { get; private set; }

    /// <summary>Largest event body accepted (never above the platform limit of 256 KB).</summary>
    public int MaxPayloadBytes { get; private set; }

    public AllowedDestinations AllowedDestinations { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static TenantPolicy Create(Guid tenantId, PolicyDefaults defaults, AllowedDestinations destinations, DateTimeOffset now) => new()
    {
        TenantId = tenantId,
        RateLimitPerSec = defaults.RateLimitPerSec,
        Burst = defaults.Burst,
        DailyEventQuota = defaults.DailyEventQuota,
        MaxPayloadBytes = defaults.MaxPayloadBytes,
        AllowedDestinations = destinations,
        UpdatedAt = now,
    };

    public void Update(double? ratePerSec, int? burst, int? dailyEventQuota, int? maxPayloadBytes, DateTimeOffset now)
    {
        RateLimitPerSec = ratePerSec ?? RateLimitPerSec;
        Burst = burst ?? Burst;
        DailyEventQuota = dailyEventQuota ?? DailyEventQuota;
        MaxPayloadBytes = maxPayloadBytes ?? MaxPayloadBytes;
        UpdatedAt = now;
    }
}
