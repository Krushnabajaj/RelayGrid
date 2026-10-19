using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using RelayGrid.Contracts;
using RelayGrid.Messaging.Outbox;
using RelayGrid.WebhookService.Domain;
using RelayGrid.WebhookService.Infrastructure;

namespace RelayGrid.WebhookService.Api;

public sealed record DeliveryResponse(
    string Id,
    string EventId,
    string EventType,
    string EndpointId,
    string EndpointUrl,
    string State,
    int AttemptCount,
    int ReplayGeneration,
    int? LastStatusCode,
    string? LastError,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CompletedAt);

public sealed record AttemptResponse(
    string Id,
    int ReplayGeneration,
    int AttemptNumber,
    string Outcome,
    int? StatusCode,
    int DurationMs,
    string? ErrorKind,
    string? ErrorMessage,
    string? ResponseSnippet,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    bool Superseded,
    string? TraceId);

public sealed record DeliveryDetailResponse(DeliveryResponse Delivery, IReadOnlyList<AttemptResponse> Attempts);

/// <summary>Delivery history (FR-W14), replay (FR-W10) and cancellation (FR-W11).</summary>
internal static class DeliveriesApi
{
    public static RouteGroupBuilder MapDeliveriesApi(this RouteGroupBuilder v1)
    {
        var deliveries = v1.MapGroup("/deliveries").WithTags("Deliveries");
        deliveries.MapGet("/", ListDeliveries);
        deliveries.MapGet("/{id}", GetDelivery);
        deliveries.MapPost("/{id}:replay", ReplayDelivery);
        deliveries.MapPost("/{id}:cancel", CancelDelivery);
        return v1;
    }

    private static async Task<Results<Ok<Page<DeliveryResponse>>, ValidationProblem>> ListDeliveries(
        WebhooksDbContext db, int? limit, string? cursor, string? state, string? endpointId, string? eventId, CancellationToken ct)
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

        var states = new List<DeliveryState>();
        foreach (var name in (state ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                states.Add(DeliveryStates.Parse(name));
            }
            catch (FormatException)
            {
                errors["state"] = ["Use pending, retrying, succeeded, failed, dead_lettered or cancelled (comma-separated for several)."];
            }
        }

        Guid endpointGuid = default, eventGuid = default;
        if (endpointId is not null && !PrefixedId.TryParse(PrefixedId.Endpoint, endpointId, out endpointGuid))
        {
            errors["endpointId"] = ["Use an endpoint id such as ep_…"];
        }

        if (eventId is not null && !PrefixedId.TryParse(PrefixedId.Event, eventId, out eventGuid))
        {
            errors["eventId"] = ["Use an event id such as evt_…"];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var query = db.Deliveries.AsNoTracking();
        if (states.Count > 0)
        {
            query = query.Where(d => states.Contains(d.State));
        }

        if (endpointId is not null)
        {
            query = query.Where(d => d.EndpointId == endpointGuid);
        }

        if (eventId is not null)
        {
            query = query.Where(d => d.EventId == eventGuid);
        }

        if (cursor is not null)
        {
            query = query.Where(d => EF.Functions.LessThan(ValueTuple.Create(d.CreatedAt, d.Id), ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        var rows = await Project(db, query.OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id).Take(pageSize + 1)).ToListAsync(ct);
        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows[..pageSize] : rows;
        var next = hasMore ? new Cursor(page[^1].Delivery.CreatedAt, page[^1].Delivery.Id).Encode() : null;
        return TypedResults.Ok(new Page<DeliveryResponse>(page.ConvertAll(r => ToResponse(r.Delivery, r.EventType, r.EndpointUrl)), next));
    }

    private static async Task<Results<Ok<DeliveryDetailResponse>, NotFound>> GetDelivery(string id, WebhooksDbContext db, CancellationToken ct)
    {
        if (!PrefixedId.TryParse(PrefixedId.Delivery, id, out var deliveryId))
        {
            return TypedResults.NotFound();
        }

        var row = await Project(db, db.Deliveries.AsNoTracking().Where(d => d.Id == deliveryId)).FirstOrDefaultAsync(ct);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var attempts = await db.DeliveryAttempts.AsNoTracking()
            .Where(a => a.DeliveryId == deliveryId)
            .OrderBy(a => a.ReplayGeneration).ThenBy(a => a.AttemptNumber).ThenBy(a => a.FinishedAt)
            .ToListAsync(ct);
        return TypedResults.Ok(new DeliveryDetailResponse(
            ToResponse(row.Delivery, row.EventType, row.EndpointUrl),
            attempts.ConvertAll(a => new AttemptResponse(
                $"att_{a.Id:N}", a.ReplayGeneration, a.AttemptNumber, a.Outcome, a.StatusCode, a.DurationMs, a.ErrorKind, a.ErrorMessage,
                a.ResponseSnippet, a.StartedAt, a.FinishedAt, a.Superseded, a.TraceId))));
    }

    private static async Task<Results<Accepted<DeliveryResponse>, NotFound, ProblemHttpResult>> ReplayDelivery(
        string id, WebhooksDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (delivery, endpoint) = await Load(db, id, ct);
        if (delivery is null || endpoint is null)
        {
            return TypedResults.NotFound();
        }

        if (delivery.State is not (DeliveryState.Failed or DeliveryState.DeadLettered))
        {
            return Conflict("Not replayable", $"Only failed or dead-lettered deliveries can be replayed; this one is {DeliveryStates.ToName(delivery.State)}.");
        }

        if (endpoint.DeletedAt is not null || !endpoint.Enabled)
        {
            return Conflict("Endpoint inactive", "Enable the endpoint (or restore it) before replaying deliveries to it.");
        }

        var now = clock.GetUtcNow();
        delivery.TransitionTo(DeliveryState.Pending, now); // new replay generation → a new job
        db.Outbox.Add(OutboxMessage.Create(
            new DeliveryRequestedV1(Guid.CreateVersion7(now), now, delivery.TenantId, delivery.Id, delivery.EventId, delivery.EndpointId, delivery.ReplayGeneration, RetryPolicies.ToName(endpoint.RetryPolicy)),
            now));
        await db.SaveChangesAsync(ct);
        var evt = await db.Events.AsNoTracking().SingleAsync(e => e.Id == delivery.EventId, ct);
        var response = ToResponse(delivery, evt.EventType, endpoint.Url);
        return TypedResults.Accepted($"/v1/deliveries/{response.Id}", response);
    }

    private static async Task<Results<Ok<DeliveryResponse>, NotFound, ProblemHttpResult>> CancelDelivery(
        string id, WebhooksDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (delivery, endpoint) = await Load(db, id, ct);
        if (delivery is null || endpoint is null)
        {
            return TypedResults.NotFound();
        }

        if (DeliveryStates.IsTerminal(delivery.State))
        {
            return Conflict("Not cancellable", $"Only pending or retrying deliveries can be cancelled; this one is {DeliveryStates.ToName(delivery.State)}.");
        }

        var now = clock.GetUtcNow();
        delivery.TransitionTo(DeliveryState.Cancelled, now);
        db.Outbox.Add(OutboxMessage.Create(new DeliveryCancelRequestedV1(Guid.CreateVersion7(now), now, delivery.TenantId, delivery.Id, delivery.ReplayGeneration), now));
        await db.SaveChangesAsync(ct);
        var evt = await db.Events.AsNoTracking().SingleAsync(e => e.Id == delivery.EventId, ct);
        return TypedResults.Ok(ToResponse(delivery, evt.EventType, endpoint.Url));
    }

    private static async Task<(Delivery? Delivery, WebhookEndpoint? Endpoint)> Load(WebhooksDbContext db, string id, CancellationToken ct)
    {
        if (!PrefixedId.TryParse(PrefixedId.Delivery, id, out var deliveryId)
            || await db.Deliveries.FirstOrDefaultAsync(d => d.Id == deliveryId, ct) is not { } delivery)
        {
            return (null, null);
        }

        // Soft-deleted endpoints still own their history; the tenant filter on the delivery already scoped the lookup.
        var endpoint = await db.Endpoints.IgnoreQueryFilters([WebhooksDbContext.SoftDeleteFilter]).FirstOrDefaultAsync(e => e.Id == delivery.EndpointId, ct);
        return (delivery, endpoint);
    }

    private sealed record Row(Delivery Delivery, string EventType, string EndpointUrl);

    private static IQueryable<Row> Project(WebhooksDbContext db, IQueryable<Delivery> deliveries) =>
        from d in deliveries
        join e in db.Events on d.EventId equals e.Id
        join ep in db.Endpoints.IgnoreQueryFilters([WebhooksDbContext.SoftDeleteFilter]) on d.EndpointId equals ep.Id
        select new Row(d, e.EventType, ep.Url);

    private static DeliveryResponse ToResponse(Delivery d, string eventType, string endpointUrl) => new(
        PrefixedId.Format(PrefixedId.Delivery, d.Id),
        PrefixedId.Format(PrefixedId.Event, d.EventId),
        eventType,
        PrefixedId.Format(PrefixedId.Endpoint, d.EndpointId),
        endpointUrl,
        DeliveryStates.ToName(d.State),
        d.AttemptCount,
        d.ReplayGeneration,
        d.LastStatusCode,
        d.LastError,
        d.NextAttemptAt,
        d.CreatedAt,
        d.UpdatedAt,
        d.CompletedAt);

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
