using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RelayGrid.Policy.Domain;
using RelayGrid.Policy.Infrastructure;

namespace RelayGrid.Policy.Services;

/// <summary>A key as listed: the prefix identifies it, the secret is never returned again.</summary>
public sealed record ApiKeyView(Guid Id, string? Name, string Prefix, IReadOnlyList<string> Scopes, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? RevokedAt, DateTimeOffset? LastUsedAt, Guid? ReplacedByKeyId)
{
    public static ApiKeyView From(ApiKey k) => new(k.Id, k.Name, k.Prefix, k.Scopes, k.CreatedAt, k.ExpiresAt, k.RevokedAt, k.LastUsedAt, k.ReplacedByKeyId);
}

/// <summary>A newly issued key; <see cref="Plaintext"/> exists only in this response.</summary>
public sealed record IssuedApiKey(ApiKeyView Key, string Plaintext);

public enum KeyOperationError
{
    None,
    NotFound,
    TooManyKeys,
    AlreadyRotated,
    Inactive,
}

/// <summary><see cref="PreviousKeyExpiresAt"/> is set by rotation: when the replaced key stops working.</summary>
public sealed record KeyOperationResult(IssuedApiKey? Issued, KeyOperationError Error, DateTimeOffset? PreviousKeyExpiresAt = null);

/// <summary>Create, list, rotate and revoke API keys (ADR-0008). Every change writes an audit row in the same transaction.</summary>
public sealed class ApiKeyService(
    PolicyDbContext db,
    ApiKeyAuthenticator authenticator,
    IKeyRevocationBus revocations,
    TimeProvider clock,
    IOptions<PolicyOptions> options,
    ILogger<ApiKeyService> logger)
{
    private readonly PolicyOptions _options = options.Value;

    public async Task<KeyOperationResult> CreateAsync(Guid tenantId, string? name, IReadOnlyList<string> scopes, AuditContext audit, CancellationToken ct)
    {
        var now = clock.UtcNow();
        if (await CountActiveAsync(tenantId, now, ct) >= _options.MaxActiveKeysPerTenant)
        {
            return new(null, KeyOperationError.TooManyKeys);
        }

        var issued = Issue(tenantId, name, scopes, audit, now);
        await db.SaveChangesAsync(ct);
        return new(issued, KeyOperationError.None);
    }

    public async Task<IReadOnlyList<ApiKeyView>> ListAsync(Guid tenantId, CancellationToken ct)
    {
        var keys = await db.ApiKeys.AsNoTracking()
            .Where(k => k.TenantId == tenantId)
            .OrderByDescending(k => k.CreatedAt)
            .ThenByDescending(k => k.Id)
            .ToListAsync(ct);
        return keys.ConvertAll(ApiKeyView.From);
    }

    /// <summary>
    /// Issues a replacement with the same name and scopes; the old key keeps working for
    /// <see cref="PolicyOptions.KeyRotationOverlap"/> (default 24 h) so clients can switch without downtime.
    /// </summary>
    public async Task<KeyOperationResult> RotateAsync(Guid tenantId, Guid keyId, AuditContext audit, CancellationToken ct)
    {
        var now = clock.UtcNow();
        var old = await db.ApiKeys.SingleOrDefaultAsync(k => k.Id == keyId && k.TenantId == tenantId, ct);
        if (old is null)
        {
            return new(null, KeyOperationError.NotFound);
        }

        if (!old.IsActive(now))
        {
            return new(null, KeyOperationError.Inactive);
        }

        if (old.ReplacedByKeyId is not null)
        {
            return new(null, KeyOperationError.AlreadyRotated);
        }

        // Rotation briefly adds one active key (the old one stays valid during the overlap), hence "<=" not "<".
        if (await CountActiveAsync(tenantId, now, ct) > _options.MaxActiveKeysPerTenant)
        {
            return new(null, KeyOperationError.TooManyKeys);
        }

        var issued = Issue(tenantId, old.Name, old.Scopes, audit, now);
        old.MarkRotated(issued.Key.Id, now, _options.KeyRotationOverlap);
        db.AuditLog.Add(AuditEntry.Create(tenantId, audit, AuditActions.KeyRotated, "api_key", KeyIds.Format(old.Id), now,
            JsonSerializer.Serialize(new { prefix = old.Prefix, replacedBy = KeyIds.Format(issued.Key.Id), expiresAt = old.ExpiresAt })));
        await db.SaveChangesAsync(ct);
        await InvalidateEverywhereAsync(old.Prefix, ct);
        return new(issued, KeyOperationError.None, old.ExpiresAt);
    }


    /// <summary>Revokes immediately. Idempotent: revoking a revoked key succeeds without a second audit row.</summary>
    public async Task<KeyOperationError> RevokeAsync(Guid tenantId, Guid keyId, AuditContext audit, CancellationToken ct)
    {
        var key = await db.ApiKeys.SingleOrDefaultAsync(k => k.Id == keyId && k.TenantId == tenantId, ct);
        if (key is null)
        {
            return KeyOperationError.NotFound;
        }

        if (key.RevokedAt is null)
        {
            var now = clock.UtcNow();
            key.Revoke(now);
            db.AuditLog.Add(AuditEntry.Create(tenantId, audit, AuditActions.KeyRevoked, "api_key", KeyIds.Format(key.Id), now,
                JsonSerializer.Serialize(new { prefix = key.Prefix })));
            await db.SaveChangesAsync(ct);
        }

        await InvalidateEverywhereAsync(key.Prefix, ct);
        return KeyOperationError.None;
    }

    /// <summary>Adds a key and its audit row to the unit of work; the caller saves.</summary>
    internal IssuedApiKey Issue(Guid tenantId, string? name, IEnumerable<string> scopes, AuditContext audit, DateTimeOffset now)
    {
        var generated = ApiKeyFormat.Generate();
        var key = ApiKey.Create(tenantId, name, scopes, generated, now);
        db.ApiKeys.Add(key);
        db.AuditLog.Add(AuditEntry.Create(tenantId, audit, AuditActions.KeyCreated, "api_key", KeyIds.Format(key.Id), now,
            JsonSerializer.Serialize(new { prefix = key.Prefix, scopes = key.Scopes, name = key.Name })));
        return new IssuedApiKey(ApiKeyView.From(key), generated.Plaintext);
    }

    private Task<int> CountActiveAsync(Guid tenantId, DateTimeOffset now, CancellationToken ct) =>
        db.ApiKeys.CountAsync(k => k.TenantId == tenantId && k.RevokedAt == null && (k.ExpiresAt == null || k.ExpiresAt > now), ct);

    /// <summary>Evicts the cached key here and asks the other Gateway instances to do the same.</summary>
    internal async Task InvalidateEverywhereAsync(string prefix, CancellationToken ct)
    {
        authenticator.Invalidate(prefix);
        try
        {
            await revocations.PublishAsync(prefix, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Other instances fall back to their cache TTL (≤ 30 s).
            logger.LogWarning(e, "Could not broadcast cache invalidation for key prefix {Prefix}; other instances refresh within the cache TTL", prefix);
        }
    }
}
