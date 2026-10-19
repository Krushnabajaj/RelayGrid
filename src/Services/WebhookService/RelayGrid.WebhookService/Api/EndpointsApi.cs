using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using RelayGrid.Outbound;
using RelayGrid.WebhookService.Domain;
using RelayGrid.WebhookService.Infrastructure;

namespace RelayGrid.WebhookService.Api;

/// <summary>Endpoints and subscriptions (FR-W01, FR-W02). Unknown or foreign ids return 404, never 403.</summary>
internal static class EndpointsApi
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;

    public static RouteGroupBuilder MapEndpointsApi(this RouteGroupBuilder v1)
    {
        var endpoints = v1.MapGroup("/endpoints").WithTags("Endpoints");
        endpoints.MapPost("/", CreateEndpoint);
        endpoints.MapGet("/", ListEndpoints);
        endpoints.MapGet("/{id}", GetEndpoint);
        endpoints.MapPatch("/{id}", UpdateEndpoint);
        endpoints.MapDelete("/{id}", DeleteEndpoint);
        endpoints.MapPost("/{id}/secret:rotate", RotateSecret);

        endpoints.MapPost("/{id}/subscriptions", CreateSubscription);
        endpoints.MapGet("/{id}/subscriptions", ListSubscriptions);
        endpoints.MapDelete("/{id}/subscriptions/{subscriptionId}", DeleteSubscription);
        return v1;
    }

    public static readonly TimeSpan SecretRotationOverlap = TimeSpan.FromHours(24);

    private static async Task<Results<Ok<EndpointResponse>, NotFound>> RotateSecret(
        string id, WebhooksDbContext db, SecretProtector protector, TimeProvider clock, CancellationToken ct)
    {
        var endpoint = await FindEndpoint(db, id, ct);
        if (endpoint is null)
        {
            return TypedResults.NotFound();
        }

        // The old secret keeps signing for 24 h alongside the new one, so receivers can switch without dropping webhooks.
        var secret = StandardWebhooks.GenerateSecret();
        endpoint.RotateSigningSecret(protector.Protect(secret, endpoint.Id), SecretRotationOverlap, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(EndpointResponse.From(endpoint, secret));
    }

    private static async Task<Results<Created<EndpointResponse>, ValidationProblem>> CreateEndpoint(
        CreateEndpointRequest request, WebhooksDbContext db, TenantContext tenant, EndpointUrlPolicy urlPolicy, SecretProtector protector, TimeProvider clock, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (urlPolicy.Validate(request.Url, out var uri) is { } urlError)
        {
            errors["url"] = [urlError];
        }

        ValidateDescription(request.Description, errors);
        var timeoutMs = request.TimeoutMs ?? WebhookEndpoint.DefaultTimeoutMs;
        ValidateTimeout(timeoutMs, errors);
        var retryPolicy = RetryPolicyName.Standard;
        if (request.RetryPolicy is not null && !RetryPolicies.TryParse(request.RetryPolicy, out retryPolicy))
        {
            errors["retryPolicy"] = [RetryPolicyError];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var endpoint = WebhookEndpoint.Create(tenant.TenantId, uri!, request.Description, timeoutMs, retryPolicy, clock.GetUtcNow());
        var secret = StandardWebhooks.GenerateSecret();
        endpoint.SetSigningSecret(protector.Protect(secret, endpoint.Id));
        db.Endpoints.Add(endpoint);
        await db.SaveChangesAsync(ct);

        // The only time the plaintext signing secret is returned (besides rotation). It is stored encrypted.
        var response = EndpointResponse.From(endpoint, secret);
        return TypedResults.Created($"/v1/endpoints/{response.Id}", response);
    }

    private static async Task<Results<Ok<Page<EndpointResponse>>, ValidationProblem>> ListEndpoints(
        WebhooksDbContext db, int? limit, string? cursor, CancellationToken ct)
    {
        var pageSize = limit ?? DefaultPageSize;
        var errors = new Dictionary<string, string[]>();
        if (pageSize is < 1 or > MaxPageSize)
        {
            errors["limit"] = [$"Use a limit between 1 and {MaxPageSize}."];
        }

        Cursor after = default;
        if (cursor is not null && !Cursor.TryDecode(cursor, out after))
        {
            errors["cursor"] = ["This cursor is not valid. Use the nextCursor value from a previous page."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var query = db.Endpoints.AsNoTracking();
        if (cursor is not null)
        {
            query = query.Where(e => EF.Functions.LessThan(
                ValueTuple.Create(e.CreatedAt, e.Id),
                ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        var rows = await query
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Take(pageSize + 1)
            .ToListAsync(ct);

        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows[..pageSize] : rows;
        var next = hasMore ? new Cursor(page[^1].CreatedAt, page[^1].Id).Encode() : null;
        return TypedResults.Ok(new Page<EndpointResponse>(page.ConvertAll(e => EndpointResponse.From(e)), next));
    }

    private static async Task<Results<Ok<EndpointResponse>, NotFound>> GetEndpoint(string id, WebhooksDbContext db, CancellationToken ct)
    {
        var endpoint = await FindEndpoint(db, id, ct);
        return endpoint is null ? TypedResults.NotFound() : TypedResults.Ok(EndpointResponse.From(endpoint));
    }

    private static async Task<Results<Ok<EndpointResponse>, NotFound, ValidationProblem>> UpdateEndpoint(
        string id, UpdateEndpointRequest request, WebhooksDbContext db, EndpointUrlPolicy urlPolicy, TimeProvider clock, CancellationToken ct)
    {
        var endpoint = await FindEndpoint(db, id, ct);
        if (endpoint is null)
        {
            return TypedResults.NotFound();
        }

        var errors = new Dictionary<string, string[]>();
        Uri? uri = null;
        if (request.Url is not null && urlPolicy.Validate(request.Url, out uri) is { } urlError)
        {
            errors["url"] = [urlError];
        }

        ValidateDescription(request.Description, errors);
        if (request.TimeoutMs is { } timeoutMs)
        {
            ValidateTimeout(timeoutMs, errors);
        }

        RetryPolicyName? retryPolicy = null;
        if (request.RetryPolicy is not null)
        {
            if (RetryPolicies.TryParse(request.RetryPolicy, out var parsed))
            {
                retryPolicy = parsed;
            }
            else
            {
                errors["retryPolicy"] = [RetryPolicyError];
            }
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        endpoint.Update(uri, request.Description, request.Enabled, request.TimeoutMs, retryPolicy, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(EndpointResponse.From(endpoint));
    }

    private static async Task<Results<NoContent, NotFound>> DeleteEndpoint(string id, WebhooksDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var endpoint = await FindEndpoint(db, id, ct);
        if (endpoint is null)
        {
            return TypedResults.NotFound();
        }

        endpoint.Delete(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Created<SubscriptionResponse>, NotFound, ValidationProblem, ProblemHttpResult>> CreateSubscription(
        string id, CreateSubscriptionRequest request, WebhooksDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var endpoint = await FindEndpoint(db, id, ct);
        if (endpoint is null)
        {
            return TypedResults.NotFound();
        }

        if (!EventTypeName.IsValid(request.EventType))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["eventType"] = [$"Use lowercase words separated by dots, such as invoice.paid (at most {EventTypeName.MaxLength} characters), or * for every event type."],
            });
        }

        var existing = await db.Subscriptions.Where(s => s.EndpointId == endpoint.Id).Select(s => s.EventType).ToListAsync(ct);
        if (existing.Contains(request.EventType!))
        {
            return DuplicateSubscription(request.EventType!);
        }

        if (existing.Count >= Subscription.MaxPerEndpoint)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Too many subscriptions",
                detail: $"An endpoint can have at most {Subscription.MaxPerEndpoint} subscriptions. Use * to receive every event type.");
        }

        var subscription = Subscription.Create(endpoint, request.EventType!, clock.GetUtcNow());
        db.Subscriptions.Add(subscription);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent request created the same subscription between our check and insert.
            return DuplicateSubscription(request.EventType!);
        }

        var response = SubscriptionResponse.From(subscription);
        return TypedResults.Created($"/v1/endpoints/{response.EndpointId}/subscriptions/{response.Id}", response);
    }

    private static async Task<Results<Ok<IReadOnlyList<SubscriptionResponse>>, NotFound>> ListSubscriptions(string id, WebhooksDbContext db, CancellationToken ct)
    {
        var endpoint = await FindEndpoint(db, id, ct);
        if (endpoint is null)
        {
            return TypedResults.NotFound();
        }

        var subscriptions = await db.Subscriptions.AsNoTracking()
            .Where(s => s.EndpointId == endpoint.Id)
            .OrderBy(s => s.EventType)
            .ToListAsync(ct);
        return TypedResults.Ok<IReadOnlyList<SubscriptionResponse>>(subscriptions.ConvertAll(SubscriptionResponse.From));
    }

    private static async Task<Results<NoContent, NotFound>> DeleteSubscription(string id, string subscriptionId, WebhooksDbContext db, CancellationToken ct)
    {
        var endpoint = await FindEndpoint(db, id, ct);
        if (endpoint is null || !PrefixedId.TryParse(PrefixedId.Subscription, subscriptionId, out var subId))
        {
            return TypedResults.NotFound();
        }

        var deleted = await db.Subscriptions.Where(s => s.Id == subId && s.EndpointId == endpoint.Id).ExecuteDeleteAsync(ct);
        return deleted == 0 ? TypedResults.NotFound() : TypedResults.NoContent();
    }

    private const string RetryPolicyError = $"Use '{RetryPolicies.StandardName}' or '{RetryPolicies.DemoFastName}'.";

    private static Task<WebhookEndpoint?> FindEndpoint(WebhooksDbContext db, string id, CancellationToken ct) =>
        PrefixedId.TryParse(PrefixedId.Endpoint, id, out var guid)
            ? db.Endpoints.FirstOrDefaultAsync(e => e.Id == guid, ct)
            : Task.FromResult<WebhookEndpoint?>(null);

    private static void ValidateDescription(string? description, Dictionary<string, string[]> errors)
    {
        if (description is { Length: > WebhookEndpoint.MaxDescriptionLength })
        {
            errors["description"] = [$"Keep the description to {WebhookEndpoint.MaxDescriptionLength} characters or fewer."];
        }
    }

    private static void ValidateTimeout(int timeoutMs, Dictionary<string, string[]> errors)
    {
        if (timeoutMs is < WebhookEndpoint.MinTimeoutMs or > WebhookEndpoint.MaxTimeoutMs)
        {
            errors["timeoutMs"] = [$"Use a timeout between {WebhookEndpoint.MinTimeoutMs} and {WebhookEndpoint.MaxTimeoutMs} milliseconds."];
        }
    }

    private static ProblemHttpResult DuplicateSubscription(string eventType) => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Already subscribed",
        detail: $"This endpoint is already subscribed to '{eventType}'.");
}
