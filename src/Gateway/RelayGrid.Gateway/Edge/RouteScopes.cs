using RelayGrid.Policy.Domain;

namespace RelayGrid.Gateway.Edge;

/// <summary>What a /v1 route requires: nothing (anonymous), or an authenticated key holding <see cref="Scope"/>.</summary>
public sealed record RouteRequirement(string? Scope, bool Anonymous = false, bool IsEventIngestion = false)
{
    public static RouteRequirement Public { get; } = new(null, Anonymous: true);
}

/// <summary>
/// The single table of every /v1 route the Gateway serves or forwards, and the scope each needs (SECURITY.md §3).
/// It is deny-by-default: a path that isn't listed gets 404 at the Gateway even if a service would answer it.
/// </summary>
public static class RouteScopes
{
    public static RouteRequirement? Resolve(string method, PathString path)
    {
        var segments = (path.Value ?? string.Empty).Trim('/').Split('/');
        if (segments.Length < 2 || !segments[0].Equals("v1", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var resource = segments[1].ToLowerInvariant();
        var depth = segments.Length - 2; // segments after the resource name
        var last = segments[^1];
        var read = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);
        var post = HttpMethods.IsPost(method);

        return resource switch
        {
            "sandbox" when post && depth == 0 => RouteRequirement.Public,
            "api-keys" when depth <= 1 => new(Scopes.KeysManage),
            "policy" when read && depth == 0 => new(Scopes.PoliciesRead),
            "audit-log" when read && depth == 0 => new(Scopes.PoliciesRead),
            "events" when post && depth == 0 => new(Scopes.EventsWrite, IsEventIngestion: true),
            "events" when read => new(Scopes.EventsRead),
            "endpoints" => new(Scopes.EndpointsManage),
            "deliveries" when read => new(Scopes.EventsRead),
            "deliveries" when post && depth == 1 && IsAction(last, ":replay", ":cancel") => new(Scopes.DeliveriesReplay),
            "stats" when read => new(Scopes.EventsRead),
            "event-types" when read && depth == 0 => new(Scopes.EventsRead),
            "simulator" when depth >= 1 => new(Scopes.EndpointsManage),
            "jobs" when read => new(Scopes.EventsRead),
            "jobs" when post && depth == 1 && IsAction(last, ":cancel") => new(Scopes.DeliveriesReplay),
            "workers" when read => new(Scopes.EventsRead),
            _ => null,
        };
    }

    private static bool IsAction(string segment, params string[] actions) =>
        actions.Any(a => segment.EndsWith(a, StringComparison.OrdinalIgnoreCase) && segment.Length > a.Length);
}
