using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using RelayGrid.WebhookService.Infrastructure;

namespace RelayGrid.WebhookService.Api;

public sealed record EventTypeResponse(string Name, int Events, DateTimeOffset? LastSeenAt, int Subscriptions);

/// <summary>
/// The event types a tenant actually uses (sent or subscribed to), derived from its data rather than a separate
/// registry, so the dashboard can offer real choices without asking users to pre-declare types.
/// </summary>
internal static class EventTypesApi
{
    public static RouteGroupBuilder MapEventTypesApi(this RouteGroupBuilder v1)
    {
        v1.MapGet("/event-types", List).WithTags("Events");
        return v1;
    }

    private static async Task<Ok<IReadOnlyList<EventTypeResponse>>> List(WebhooksDbContext db, CancellationToken ct)
    {
        var sent = await db.Events.GroupBy(e => e.EventType)
            .Select(g => new { Name = g.Key, Count = g.Count(), Last = g.Max(e => e.AcceptedAt) })
            .ToListAsync(ct);
        var subscribed = await db.Subscriptions.GroupBy(s => s.EventType)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var names = sent.Select(s => s.Name).Union(subscribed.Select(s => s.Name)).Order(StringComparer.Ordinal);
        var result = names.Select(name =>
        {
            var s = sent.FirstOrDefault(x => x.Name == name);
            return new EventTypeResponse(name, s?.Count ?? 0, s?.Last, subscribed.FirstOrDefault(x => x.Name == name)?.Count ?? 0);
        }).ToList();
        return TypedResults.Ok<IReadOnlyList<EventTypeResponse>>(result);
    }
}
