using System.Text.Json;
using RelayGrid.Policy.Domain;
using RelayGrid.Policy.Services;

namespace RelayGrid.Gateway.Api;

// Public API contracts (v1) for the routes the Gateway serves itself. Secrets appear only in creation responses.

public sealed record CreateApiKeyRequest(string? Name, string[]? Scopes);

public sealed record ApiKeyResponse(
    string Id,
    string? Name,
    string Prefix,
    IReadOnlyList<string> Scopes,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? RevokedAt,
    DateTimeOffset? LastUsedAt,
    string? ReplacedBy)
{
    public static ApiKeyResponse From(ApiKeyView k, DateTimeOffset now) => new(
        KeyIds.Format(k.Id),
        k.Name,
        k.Prefix,
        k.Scopes,
        k.RevokedAt is not null ? "revoked" : k.ExpiresAt is { } e && now >= e ? "expired" : k.ReplacedByKeyId is not null ? "rotating" : "active",
        k.CreatedAt,
        k.ExpiresAt,
        k.RevokedAt,
        k.LastUsedAt,
        k.ReplacedByKeyId is { } r ? KeyIds.Format(r) : null);
}

/// <summary><see cref="ApiKey"/> is the full key: store it now, it is never shown again.</summary>
public sealed record IssuedApiKeyResponse(string ApiKey, ApiKeyResponse Key, DateTimeOffset? PreviousKeyExpiresAt = null);

public sealed record PolicyResponse(
    string TenantId,
    string TenantKind,
    DateTimeOffset? TenantExpiresAt,
    double RateLimitPerSec,
    int Burst,
    int DailyEventQuota,
    int MaxPayloadBytes,
    string AllowedDestinations,
    DateTimeOffset UpdatedAt)
{
    public static PolicyResponse From(Tenant t, TenantPolicy p) => new(
        t.Id.ToString(),
        t.Kind == Policy.Domain.TenantKind.Sandbox ? "sandbox" : "standard",
        t.ExpiresAt,
        p.RateLimitPerSec,
        p.Burst,
        p.DailyEventQuota,
        p.MaxPayloadBytes,
        p.AllowedDestinations == Policy.Domain.AllowedDestinations.SimulatorOnly ? "simulator_only" : "any_public",
        p.UpdatedAt);
}

/// <summary>
/// Returned once by <c>POST /v1/sandbox</c>. <see cref="TenantId"/> is a plain UUID; <see cref="ApiKey"/> authenticates
/// every other call until <see cref="ExpiresAt"/>.
/// </summary>
public sealed record SandboxResponse(string TenantId, DateTimeOffset ExpiresAt, string ApiKey, ApiKeyResponse Key, PolicyResponse Policy, string AllowedDestinationBaseUrl);

public sealed record AuditEntryResponse(string Id, string Actor, string Action, string TargetType, string TargetId, DateTimeOffset OccurredAt, JsonElement? Details)
{
    public static AuditEntryResponse From(AuditEntry a) => new(
        "aud_" + a.Id.ToString("N"),
        a.Actor,
        a.Action,
        a.TargetType,
        a.TargetId,
        a.OccurredAt,
        a.Details is null ? null : JsonDocument.Parse(a.Details).RootElement.Clone());
}

/// <summary>A page of results. Pass <see cref="NextCursor"/> as <c>cursor</c> to get the next (older) page; null means no more.</summary>
public sealed record Page<T>(IReadOnlyList<T> Data, string? NextCursor);
