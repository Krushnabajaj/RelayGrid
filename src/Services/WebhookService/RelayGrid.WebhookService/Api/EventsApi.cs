using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using RelayGrid.WebhookService.Domain;
using RelayGrid.Contracts;
using RelayGrid.Messaging.Outbox;
using RelayGrid.Observability;
using RelayGrid.WebhookService.Infrastructure;

namespace RelayGrid.WebhookService.Api;

/// <summary>
/// Event acceptance (FR-W03, FR-W04). The event, one delivery per matching endpoint, and one outbox message per
/// delivery are written in a single transaction; 202 is returned only after it commits.
/// </summary>
internal static class EventsApi
{
    public const long MaxBodyBytes = 256 * 1024;
    private static readonly TimeSpan MaxClockSkew = TimeSpan.FromDays(1);

    public static RouteGroupBuilder MapEventsApi(this RouteGroupBuilder v1)
    {
        var events = v1.MapGroup("/events").WithTags("Events");
        events.MapPost("/", AcceptEvent);
        events.MapGet("/", ListEvents);
        events.MapGet("/{id}", GetEvent);
        return v1;
    }

    private static async Task<Results<Accepted<EventAcceptedResponse>, ValidationProblem, ProblemHttpResult>> AcceptEvent(
        CreateEventRequest request,
        [FromHeader(Name = Idempotency.HeaderName)] string? idempotencyKey,
        HttpContext http,
        WebhooksDbContext db,
        TenantContext tenant,
        TimeProvider clock,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var errors = Validate(request, idempotencyKey, now);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var eventType = request.EventType!;
        var payload = request.Payload!.Value;
        var requestHash = idempotencyKey is null ? null : Idempotency.RequestHash(eventType, payload, request.OccurredAt);

        if (idempotencyKey is not null && await FindByKey(db, idempotencyKey, ct) is { } existing)
        {
            return await Replay(http, db, existing, requestHash!, ct);
        }

        var evt = WebhookEvent.Accept(tenant.TenantId, eventType, payload.GetRawText(), request.OccurredAt, idempotencyKey, requestHash, now);
        var targets = await MatchingEndpoints(db, eventType, ct);
        var deliveries = new List<Delivery>(targets.Count);
        db.Events.Add(evt);
        foreach (var (endpointId, retryPolicy) in targets)
        {
            var delivery = Delivery.Create(evt, endpointId, now);
            deliveries.Add(delivery);
            db.Deliveries.Add(delivery);
            db.Outbox.Add(OutboxMessage.Create(
                new DeliveryRequestedV1(Guid.CreateVersion7(now), evt.AcceptedAt, evt.TenantId, delivery.Id, evt.Id, endpointId, delivery.ReplayGeneration, RetryPolicies.ToName(retryPolicy)),
                evt.AcceptedAt));
        }

        try
        {
            await db.SaveChangesAsync(ct); // one transaction: event + deliveries + outbox, or nothing
        }
        catch (DbUpdateException ex) when (idempotencyKey is not null && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent request with the same key committed first; answer exactly as that request was answered.
            db.ChangeTracker.Clear();
            var winner = await FindByKey(db, idempotencyKey, ct)
                ?? throw new InvalidOperationException("Idempotency key conflict but no event found.", ex);
            return await Replay(http, db, winner, requestHash!, ct);
        }

        RelayGridTelemetry.EventsAccepted.Add(1);
        Activity.Current?.SetTag("relaygrid.event_id", PrefixedId.Format(PrefixedId.Event, evt.Id));
        Activity.Current?.SetTag("relaygrid.deliveries", deliveries.Count);
        return AcceptedResult(evt, deliveries);
    }

    private static async Task<Results<Ok<Page<EventListItem>>, ValidationProblem>> ListEvents(
        WebhooksDbContext db, int? limit, string? cursor, string? eventType, CancellationToken ct)
    {
        var pageSize = limit ?? EndpointsApi.DefaultPageSize;
        var errors = new Dictionary<string, string[]>();
        if (pageSize is < 1 or > EndpointsApi.MaxPageSize)
        {
            errors["limit"] = [$"Use a limit between 1 and {EndpointsApi.MaxPageSize}."];
        }

        Cursor after = default;
        if (cursor is not null && !Cursor.TryDecode(cursor, out after))
        {
            errors["cursor"] = ["This cursor is not valid. Use the nextCursor value from a previous page."];
        }

        if (eventType is not null && !EventTypeName.IsValid(eventType))
        {
            errors["eventType"] = ["Filter by an exact event type, such as invoice.paid."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var query = db.Events.AsNoTracking();
        if (eventType is not null && eventType != EventTypeName.Wildcard)
        {
            query = query.Where(e => e.EventType == eventType);
        }

        if (cursor is not null)
        {
            query = query.Where(e => EF.Functions.LessThan(
                ValueTuple.Create(e.AcceptedAt, e.Id),
                ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        // Project away the payload: lists stay small even when payloads are large.
        var rows = await query
            .OrderByDescending(e => e.AcceptedAt)
            .ThenByDescending(e => e.Id)
            .Take(pageSize + 1)
            .Select(e => new { e.Id, e.EventType, e.PayloadBytes, e.OccurredAt, e.AcceptedAt, e.IsSample })
            .ToListAsync(ct);

        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows[..pageSize] : rows;
        var next = hasMore ? new Cursor(page[^1].AcceptedAt, page[^1].Id).Encode() : null;
        var items = page.ConvertAll(e => new EventListItem(PrefixedId.Format(PrefixedId.Event, e.Id), e.EventType, e.PayloadBytes, e.OccurredAt, e.AcceptedAt, e.IsSample));
        return TypedResults.Ok(new Page<EventListItem>(items, next));
    }

    private static async Task<Results<Ok<EventResponse>, NotFound>> GetEvent(string id, WebhooksDbContext db, CancellationToken ct)
    {
        if (!PrefixedId.TryParse(PrefixedId.Event, id, out var eventId)
            || await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, ct) is not { } evt)
        {
            return TypedResults.NotFound();
        }

        var deliveries = await db.Deliveries.AsNoTracking().Where(d => d.EventId == evt.Id).OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).ToListAsync(ct);
        using var payload = JsonDocument.Parse(evt.Payload);
        return TypedResults.Ok(new EventResponse(
            PrefixedId.Format(PrefixedId.Event, evt.Id),
            evt.EventType,
            EventStatuses.ToName(EventStatuses.Derive(deliveries.ConvertAll(d => d.State))),
            payload.RootElement.Clone(),
            evt.PayloadBytes,
            evt.IdempotencyKey,
            evt.OccurredAt,
            evt.AcceptedAt,
            evt.IsSample,
            deliveries.ConvertAll(DeliverySummary.From)));
    }

    private static Dictionary<string, string[]> Validate(CreateEventRequest request, string? idempotencyKey, DateTimeOffset now)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.EventType is null || request.EventType == EventTypeName.Wildcard || !EventTypeName.IsValid(request.EventType))
        {
            errors["eventType"] = [$"Use lowercase words separated by dots, such as invoice.paid (at most {EventTypeName.MaxLength} characters)."];
        }

        if (request.Payload is not { ValueKind: JsonValueKind.Object })
        {
            errors["payload"] = ["Send the event data as a JSON object, for example { \"invoiceId\": \"inv_123\" }."];
        }

        if (request.OccurredAt is { } occurred && occurred > now + MaxClockSkew)
        {
            errors["occurredAt"] = ["occurredAt is more than a day in the future. Send the time the event happened, in UTC."];
        }

        if (idempotencyKey is not null && !Idempotency.IsValidKey(idempotencyKey))
        {
            errors[Idempotency.HeaderName] = [$"Use 1–{Idempotency.MaxKeyLength} visible ASCII characters, for example a UUID."];
        }

        return errors;
    }

    private static async Task<List<(Guid EndpointId, RetryPolicyName RetryPolicy)>> MatchingEndpoints(WebhooksDbContext db, string eventType, CancellationToken ct)
    {
        // One delivery per enabled endpoint, even if it is subscribed both to the exact type and to "*".
        var rows = await db.Endpoints
            .Where(e => e.Enabled && db.Subscriptions.Any(s => s.EndpointId == e.Id && (s.EventType == eventType || s.EventType == EventTypeName.Wildcard)))
            .OrderBy(e => e.Id)
            .Select(e => new { e.Id, e.RetryPolicy })
            .ToListAsync(ct);
        return rows.ConvertAll(r => (r.Id, r.RetryPolicy));
    }

    private static Task<WebhookEvent?> FindByKey(WebhooksDbContext db, string key, CancellationToken ct) =>
        db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.IdempotencyKey == key, ct);

    private static async Task<Results<Accepted<EventAcceptedResponse>, ValidationProblem, ProblemHttpResult>> Replay(
        HttpContext http, WebhooksDbContext db, WebhookEvent existing, byte[] requestHash, CancellationToken ct)
    {
        if (existing.RequestHash is null || !existing.RequestHash.AsSpan().SequenceEqual(requestHash))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Idempotency key already used",
                detail: "This Idempotency-Key was already used for a different request. Use a new key for a new event.");
        }

        var deliveries = await db.Deliveries.AsNoTracking().Where(d => d.EventId == existing.Id).ToListAsync(ct);
        http.Response.Headers[Idempotency.ReplayedHeaderName] = "true";
        return AcceptedResult(existing, deliveries);
    }

    private static Accepted<EventAcceptedResponse> AcceptedResult(WebhookEvent evt, IEnumerable<Delivery> deliveries)
    {
        var id = PrefixedId.Format(PrefixedId.Event, evt.Id);
        var accepted = deliveries
            .OrderBy(d => d.EndpointId)
            .Select(d => new AcceptedDelivery(PrefixedId.Format(PrefixedId.Delivery, d.Id), PrefixedId.Format(PrefixedId.Endpoint, d.EndpointId)))
            .ToList();
        return TypedResults.Accepted($"/v1/events/{id}", new EventAcceptedResponse(id, evt.EventType, evt.AcceptedAt, accepted));
    }
}
