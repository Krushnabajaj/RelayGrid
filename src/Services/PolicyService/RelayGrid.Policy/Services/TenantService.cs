using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RelayGrid.Policy.Domain;
using RelayGrid.Policy.Infrastructure;

namespace RelayGrid.Policy.Services;

public sealed record TenantWithKey(Tenant Tenant, TenantPolicy Policy, IssuedApiKey Key);

public sealed record PolicyChange(double? RateLimitPerSec, int? Burst, int? DailyEventQuota, int? MaxPayloadBytes);

/// <summary>Tenants, their policies, the public-demo sandbox (ADR-0009) and the audit log.</summary>
public sealed class TenantService(PolicyDbContext db, ApiKeyService keys, TimeProvider clock, IOptions<PolicyOptions> options)
{
    public const int MaxAuditPageSize = 100;
    public const int PurgeBatchSize = 500;

    private readonly PolicyOptions _options = options.Value;

    /// <summary>
    /// "Try the demo": a tenant that expires after <see cref="PolicyOptions.SandboxLifetime"/>, low limits, Simulator-only
    /// destinations, and a first key with every scope. One transaction, so a sandbox never exists without its key.
    /// </summary>
    public async Task<TenantWithKey> CreateSandboxAsync(AuditContext audit, CancellationToken ct)
    {
        var now = clock.UtcNow();
        var tenant = Tenant.CreateSandbox(now, _options.SandboxLifetime);
        var result = Add(tenant, AllowedDestinations.SimulatorOnly, AuditActions.SandboxCreated, audit, now, "sandbox");
        await db.SaveChangesAsync(ct);
        return result;
    }

    /// <summary>A permanent tenant with default limits (used by the Development-only <c>create-tenant</c> command).</summary>
    public async Task<TenantWithKey> CreateStandardAsync(string name, AuditContext audit, CancellationToken ct)
    {
        var now = clock.UtcNow();
        var tenant = Tenant.CreateStandard(name, now);
        var result = Add(tenant, AllowedDestinations.AnyPublic, AuditActions.TenantCreated, audit, now, "first key");
        await db.SaveChangesAsync(ct);
        return result;
    }

    public Task<TenantPolicy?> GetPolicyAsync(Guid tenantId, CancellationToken ct) =>
        db.TenantPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.TenantId == tenantId, ct);

    public Task<Tenant?> GetTenantAsync(Guid tenantId, CancellationToken ct) =>
        db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tenantId, ct);

    /// <summary>Changes limits and records before/after values in the audit log. Gateways pick it up within the auth cache TTL.</summary>
    public async Task<TenantPolicy?> UpdatePolicyAsync(Guid tenantId, PolicyChange change, AuditContext audit, CancellationToken ct)
    {
        var policy = await db.TenantPolicies.SingleOrDefaultAsync(p => p.TenantId == tenantId, ct);
        if (policy is null)
        {
            return null;
        }

        var now = clock.UtcNow();
        var before = Describe(policy);
        policy.Update(change.RateLimitPerSec, change.Burst, change.DailyEventQuota, change.MaxPayloadBytes, now);
        db.AuditLog.Add(AuditEntry.Create(tenantId, audit, AuditActions.PolicyUpdated, "tenant_policy", tenantId.ToString(), now,
            JsonSerializer.Serialize(new { before, after = Describe(policy) })));
        await db.SaveChangesAsync(ct);

        // Policies travel with cached keys; evict them so the change applies at once (other instances: via the bus).
        var prefixes = await db.ApiKeys.AsNoTracking().Where(k => k.TenantId == tenantId).Select(k => k.Prefix).ToListAsync(ct);
        foreach (var prefix in prefixes)
        {
            await keys.InvalidateEverywhereAsync(prefix, ct);
        }

        return policy;
    }

    /// <summary>Newest first. <paramref name="before"/> is the id of the last entry of the previous page (ids are UUIDv7, so time-ordered).</summary>
    public async Task<IReadOnlyList<AuditEntry>> ListAuditAsync(Guid tenantId, int limit, Guid? before, CancellationToken ct)
    {
        var query = db.AuditLog.AsNoTracking().Where(a => a.TenantId == tenantId);
        if (before is { } cursor)
        {
            query = query.Where(a => a.Id < cursor);
        }

        return await query.OrderByDescending(a => a.Id).Take(Math.Clamp(limit, 1, MaxAuditPageSize)).ToListAsync(ct);
    }

    /// <summary>
    /// Deletes sandbox tenants whose expiry has passed, with their keys, policy, sessions (cascade) and audit rows
    /// (sandboxes have no audit retention, DATA_MODEL.md). Returns how many tenants were purged.
    /// </summary>
    public async Task<int> PurgeExpiredSandboxesAsync(CancellationToken ct)
    {
        var now = clock.UtcNow();
        var total = 0;
        while (true)
        {
            var ids = await db.Tenants
                .Where(t => t.Kind == TenantKind.Sandbox && t.ExpiresAt <= now)
                .OrderBy(t => t.ExpiresAt)
                .Select(t => t.Id)
                .Take(PurgeBatchSize)
                .ToListAsync(ct);
            if (ids.Count == 0)
            {
                return total;
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.AuditLog.Where(a => ids.Contains(a.TenantId)).ExecuteDeleteAsync(ct);
            total += await db.Tenants.Where(t => ids.Contains(t.Id)).ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);
            if (ids.Count < PurgeBatchSize)
            {
                return total;
            }
        }
    }

    private TenantWithKey Add(Tenant tenant, AllowedDestinations destinations, string action, AuditContext audit, DateTimeOffset now, string keyName)
    {
        var policy = TenantPolicy.Create(tenant.Id, _options.DefaultsFor(tenant.Kind), destinations, now);
        db.Tenants.Add(tenant);
        db.TenantPolicies.Add(policy);
        db.AuditLog.Add(AuditEntry.Create(tenant.Id, audit, action, "tenant", tenant.Id.ToString(), now,
            JsonSerializer.Serialize(new { name = tenant.Name, kind = tenant.Kind == TenantKind.Sandbox ? "sandbox" : "standard", expiresAt = tenant.ExpiresAt })));
        db.AuditLog.Add(AuditEntry.Create(tenant.Id, audit, AuditActions.PolicyCreated, "tenant_policy", tenant.Id.ToString(), now,
            JsonSerializer.Serialize(Describe(policy))));
        var key = keys.Issue(tenant.Id, keyName, Scopes.All, audit, now);
        return new TenantWithKey(tenant, policy, key);
    }

    private static object Describe(TenantPolicy p) => new
    {
        rateLimitPerSec = p.RateLimitPerSec,
        burst = p.Burst,
        dailyEventQuota = p.DailyEventQuota,
        maxPayloadBytes = p.MaxPayloadBytes,
        allowedDestinations = p.AllowedDestinations == AllowedDestinations.SimulatorOnly ? "simulator_only" : "any_public",
    };
}
