using System.Text.Json.Serialization;
using RelayGrid.WebhookService.Domain;

namespace RelayGrid.WebhookService.Api;

// Public API contracts (v1). Request fields are nullable so missing values become validation errors, not 500s.

public sealed record CreateEndpointRequest(string? Url, string? Description, int? TimeoutMs, string? RetryPolicy);

/// <summary>Partial update: omitted (null) fields stay unchanged; an empty description clears it.</summary>
public sealed record UpdateEndpointRequest(string? Url, string? Description, bool? Enabled, int? TimeoutMs, string? RetryPolicy);

public sealed record EndpointResponse(
    string Id,
    string Url,
    string? Description,
    bool Enabled,
    int TimeoutMs,
    string RetryPolicy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SigningSecret = null)
{
    /// <param name="signingSecret">Only set on create and rotate responses: the one time the plaintext secret is shown.</param>
    public static EndpointResponse From(WebhookEndpoint e, string? signingSecret = null) => new(
        PrefixedId.Format(PrefixedId.Endpoint, e.Id),
        e.Url,
        e.Description,
        e.Enabled,
        e.TimeoutMs,
        RetryPolicies.ToName(e.RetryPolicy),
        e.CreatedAt,
        e.UpdatedAt,
        signingSecret);
}

public sealed record CreateSubscriptionRequest(string? EventType);

public sealed record SubscriptionResponse(string Id, string EndpointId, string EventType, DateTimeOffset CreatedAt)
{
    public static SubscriptionResponse From(Subscription s) => new(
        PrefixedId.Format(PrefixedId.Subscription, s.Id),
        PrefixedId.Format(PrefixedId.Endpoint, s.EndpointId),
        s.EventType,
        s.CreatedAt);
}

/// <summary>A page of results. Pass <see cref="NextCursor"/> as <c>cursor</c> to get the next (older) page; null means no more.</summary>
public sealed record Page<T>(IReadOnlyList<T> Data, string? NextCursor);
