namespace RelayGrid.Policy.Domain;

/// <summary>API key scopes (SECURITY.md §3). Keys get all of them unless the creator asks for fewer.</summary>
public static class Scopes
{
    public const string EventsWrite = "events:write";
    public const string EventsRead = "events:read";
    public const string EndpointsManage = "endpoints:manage";
    public const string DeliveriesReplay = "deliveries:replay";
    public const string KeysManage = "keys:manage";
    public const string PoliciesRead = "policies:read";

    public static IReadOnlyList<string> All { get; } = [EventsWrite, EventsRead, EndpointsManage, DeliveriesReplay, KeysManage, PoliciesRead];

    public static bool IsKnown(string scope) => All.Contains(scope, StringComparer.Ordinal);
}
