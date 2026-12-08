using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RelayGrid.Policy.Domain;
using RelayGrid.Policy.Infrastructure;

namespace RelayGrid.Policy.Services;

/// <summary>The tenant policy as the Gateway enforces it, captured together with the key.</summary>
public sealed record PolicySnapshot(double RateLimitPerSec, int Burst, int DailyEventQuota, int MaxPayloadBytes, AllowedDestinations AllowedDestinations);

/// <summary>A key that passed verification, with everything the edge needs to authorise and limit the request.</summary>
public sealed record AuthenticatedKey(Guid KeyId, string Prefix, Guid TenantId, TenantKind TenantKind, IReadOnlyList<string> Scopes, PolicySnapshot Policy)
{
    public string Principal => KeyIds.Format(KeyId);

    public bool HasScope(string scope) => Scopes.Contains(scope, StringComparer.Ordinal);
}

public enum AuthenticationFailure
{
    None,
    Malformed,
    Invalid,
    Revoked,
    Expired,
    TenantInactive,
}

public sealed record AuthenticationResult(AuthenticatedKey? Key, AuthenticationFailure Failure)
{
    public static AuthenticationResult Fail(AuthenticationFailure failure) => new(null, failure);
}

/// <summary>
/// Verifies presented API keys. Lookups by prefix are cached per Gateway instance for at most 30 s
/// (<see cref="PolicyOptions.AuthCacheTtl"/>); revocation and rotation evict the entry locally at once and on other
/// instances through <see cref="IKeyRevocationBus"/>. If that broadcast is lost, the TTL bounds how long a revoked
/// key keeps working (ARCHITECTURE §13). Expiry instants are re-checked on every request, so a cached entry never
/// outlives its key's or tenant's expiry.
/// </summary>
public sealed class ApiKeyAuthenticator(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<PolicyOptions> options,
    ILogger<ApiKeyAuthenticator> logger) : IDisposable
{
    private readonly TimeSpan _ttl = options.Value.EffectiveAuthCacheTtl;

    // A private cache, so flushing it never touches anyone else's entries. Expiry uses the injected clock.
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { Clock = new ClockAdapter(clock) });

    public async Task<AuthenticationResult> AuthenticateAsync(string? presented, CancellationToken ct)
    {
        if (!ApiKeyFormat.TryParse(presented, out var prefix, out var secret))
        {
            return AuthenticationResult.Fail(AuthenticationFailure.Malformed);
        }

        var fresh = false;
        if (!_cache.TryGetValue(CacheKey(prefix), out CachedKey? entry) || entry is null)
        {
            entry = await LoadAsync(prefix, ct);
            if (entry is null)
            {
                return AuthenticationResult.Fail(AuthenticationFailure.Invalid);
            }

            _cache.Set(CacheKey(prefix), entry, _ttl);
            fresh = true;
        }

        // Verify the secret before revealing anything about the key's state.
        if (!ApiKeyFormat.Verify(secret, entry.SecretHash))
        {
            return AuthenticationResult.Fail(AuthenticationFailure.Invalid);
        }

        var now = clock.GetUtcNow();
        if (entry.RevokedAt is not null)
        {
            return AuthenticationResult.Fail(AuthenticationFailure.Revoked);
        }

        if (entry.ExpiresAt is { } expires && now >= expires)
        {
            return AuthenticationResult.Fail(AuthenticationFailure.Expired);
        }

        if (entry.TenantDisabledAt is not null || (entry.TenantExpiresAt is { } tenantExpires && now >= tenantExpires))
        {
            return AuthenticationResult.Fail(AuthenticationFailure.TenantInactive);
        }

        if (fresh)
        {
            await TouchAsync(entry.Key.KeyId, now, ct);
        }

        return new AuthenticationResult(entry.Key, AuthenticationFailure.None);
    }

    /// <summary>Drops the cached entry for <paramref name="prefix"/>; the next request reloads it from PostgreSQL.</summary>
    public void Invalidate(string prefix) => _cache.Remove(CacheKey(prefix));

    /// <summary>Drops every cached key, e.g. after invalidation messages may have been missed.</summary>
    public void InvalidateAll() => _cache.Clear();

    public void Dispose() => _cache.Dispose();

    private static string CacheKey(string prefix) => "policy:api-key:" + prefix;

    private async Task<CachedKey?> LoadAsync(string prefix, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PolicyDbContext>();
        var row = await (
                from k in db.ApiKeys.AsNoTracking()
                join t in db.Tenants.AsNoTracking() on k.TenantId equals t.Id
                join p in db.TenantPolicies.AsNoTracking() on k.TenantId equals p.TenantId
                where k.Prefix == prefix
                select new { Key = k, Tenant = t, Policy = p })
            .SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return null;
        }

        var policy = new PolicySnapshot(row.Policy.RateLimitPerSec, row.Policy.Burst, row.Policy.DailyEventQuota, row.Policy.MaxPayloadBytes, row.Policy.AllowedDestinations);
        return new CachedKey(
            new AuthenticatedKey(row.Key.Id, row.Key.Prefix, row.Tenant.Id, row.Tenant.Kind, row.Key.Scopes, policy),
            row.Key.SecretHash,
            row.Key.ExpiresAt,
            row.Key.RevokedAt,
            row.Tenant.ExpiresAt,
            row.Tenant.DisabledAt);
    }

    /// <summary>Records last use at most once per cache load (≈ once per TTL per instance), not on every request.</summary>
    private async Task TouchAsync(Guid keyId, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PolicyDbContext>();
            await db.ApiKeys.Where(k => k.Id == keyId).ExecuteUpdateAsync(s => s.SetProperty(k => k.LastUsedAt, now), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "Could not record last use of {KeyId}", KeyIds.Format(keyId));
        }
    }

#pragma warning disable CS0618 // ISystemClock is the only clock hook MemoryCacheOptions offers.
    private sealed class ClockAdapter(TimeProvider clock) : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow => clock.GetUtcNow();
    }
#pragma warning restore CS0618

    private sealed record CachedKey(
        AuthenticatedKey Key,
        byte[] SecretHash,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset? RevokedAt,
        DateTimeOffset? TenantExpiresAt,
        DateTimeOffset? TenantDisabledAt);
}
