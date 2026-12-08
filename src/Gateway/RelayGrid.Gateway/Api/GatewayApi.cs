using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using RelayGrid.Gateway.Edge;
using RelayGrid.Gateway.RateLimiting;
using RelayGrid.Policy;
using RelayGrid.Policy.Domain;
using RelayGrid.Policy.Services;

namespace RelayGrid.Gateway.Api;

/// <summary>
/// Routes served by the Gateway itself (Policy module): sandbox bootstrap, API keys, policy and audit log.
/// Authentication and scopes are enforced before these handlers run (<see cref="ApiKeyAuthenticationMiddleware"/>).
/// Foreign or unknown key ids return 404, never 403.
/// </summary>
internal static class GatewayApi
{
    public const string SandboxCreationPolicy = "sandbox-create";

    public static RouteGroupBuilder MapGatewayApi(this RouteGroupBuilder v1)
    {
        v1.MapPost("/sandbox", CreateSandbox).WithTags("Sandbox")
            .WithSummary("Create a 24-hour sandbox tenant and its first API key (no account needed)");

        var keys = v1.MapGroup("/api-keys").WithTags("API keys");
        keys.MapPost("/", CreateKey).WithSummary("Create an API key; the secret is returned once");
        keys.MapGet("/", ListKeys).WithSummary("List this tenant's keys (prefixes only)");
        keys.MapPost("/{id}:rotate", RotateKey).WithSummary("Issue a replacement; the old key keeps working for the overlap period (default 24 h)");
        keys.MapDelete("/{id}", RevokeKey).WithSummary("Revoke a key immediately");

        v1.MapGet("/policy", GetPolicy).WithTags("Policy").WithSummary("This tenant's limits and allowed destinations");
        v1.MapGet("/audit-log", ListAudit).WithTags("Policy").WithSummary("Security-relevant changes, newest first");
        return v1;
    }

    private static async Task<Results<Created<SandboxResponse>, ProblemHttpResult>> CreateSandbox(
        HttpContext http, TenantService tenants, RateLimiter limiter, GatewayMetrics metrics, IOptions<GatewayOptions> gateway,
        IOptions<PolicyOptions> policy, TimeProvider clock, CancellationToken ct)
    {
        var ipHash = ClientAddress.Hash(http.Connection.RemoteIpAddress);
        var perHour = Math.Max(1, gateway.Value.SandboxCreationsPerHour);
        var decision = await limiter.AcquireAsync([new BucketSpec(SandboxCreationPolicy, $"ip:{ipHash}:sandbox", perHour / 3600.0, perHour)]);
        RateLimitHeaders.Apply(http.Response, decision, null);
        if (!decision.Allowed)
        {
            metrics.Rejected(SandboxCreationPolicy);
            RateLimitHeaders.ApplyRetryAfter(http.Response, decision.RetryAfterSeconds);
            return TypedResults.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Too many sandboxes",
                detail: $"One address may create {perHour} sandboxes per hour. Retry after {decision.RetryAfterSeconds} s, or keep using the sandbox you have.",
                extensions: new Dictionary<string, object?> { ["policy"] = SandboxCreationPolicy, ["retryAfterSeconds"] = decision.RetryAfterSeconds });
        }

        var created = await tenants.CreateSandboxAsync(new AuditContext("anonymous", ipHash), ct);
        var now = clock.GetUtcNow();
        return TypedResults.Created("/v1/policy", new SandboxResponse(
            created.Tenant.Id.ToString(),
            created.Tenant.ExpiresAt!.Value,
            created.Key.Plaintext,
            ApiKeyResponse.From(created.Key.Key, now),
            PolicyResponse.From(created.Tenant, created.Policy),
            policy.Value.SimulatorBaseUrl));
    }

    private static async Task<Results<Created<IssuedApiKeyResponse>, ValidationProblem, ProblemHttpResult>> CreateKey(
        CreateApiKeyRequest request, HttpContext http, ApiKeyService keys, TimeProvider clock, CancellationToken ct)
    {
        var caller = http.RequireKey();
        var errors = new Dictionary<string, string[]>();
        if (request.Name is { Length: > ApiKey.MaxNameLength })
        {
            errors["name"] = [$"Use at most {ApiKey.MaxNameLength} characters."];
        }

        var scopes = request.Scopes ?? [.. caller.Scopes];
        if (scopes.Length == 0)
        {
            errors["scopes"] = ["Give the key at least one scope, or omit 'scopes' to copy yours."];
        }
        else if (scopes.FirstOrDefault(s => !Scopes.IsKnown(s)) is { } unknown)
        {
            errors["scopes"] = [$"Unknown scope '{unknown}'. Valid scopes: {string.Join(", ", Scopes.All)}."];
        }
        else if (scopes.FirstOrDefault(s => !caller.HasScope(s)) is { } notHeld)
        {
            // A key can never mint a key more powerful than itself.
            errors["scopes"] = [$"You can only grant scopes your own key has; '{notHeld}' is not one of them."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var result = await keys.CreateAsync(caller.TenantId, string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim(), scopes, Audit(http, caller), ct);
        if (result.Issued is not { } issued)
        {
            return TooManyKeys();
        }

        var response = new IssuedApiKeyResponse(issued.Plaintext, ApiKeyResponse.From(issued.Key, clock.GetUtcNow()));
        return TypedResults.Created($"/v1/api-keys/{response.Key.Id}", response);
    }

    private static async Task<Ok<Page<ApiKeyResponse>>> ListKeys(HttpContext http, ApiKeyService keys, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var list = await keys.ListAsync(http.RequireKey().TenantId, ct);
        return TypedResults.Ok(new Page<ApiKeyResponse>([.. list.Select(k => ApiKeyResponse.From(k, now))], null));
    }

    private static async Task<Results<Ok<IssuedApiKeyResponse>, NotFound, ProblemHttpResult>> RotateKey(
        string id, HttpContext http, ApiKeyService keys, TimeProvider clock, CancellationToken ct)
    {
        var caller = http.RequireKey();
        if (!KeyIds.TryParse(id, out var keyId))
        {
            return TypedResults.NotFound();
        }

        var result = await keys.RotateAsync(caller.TenantId, keyId, Audit(http, caller), ct);
        return result.Error switch
        {
            KeyOperationError.None => TypedResults.Ok(new IssuedApiKeyResponse(result.Issued!.Plaintext, ApiKeyResponse.From(result.Issued.Key, clock.GetUtcNow()), result.PreviousKeyExpiresAt)),
            KeyOperationError.NotFound => TypedResults.NotFound(),
            KeyOperationError.TooManyKeys => TooManyKeys(),
            KeyOperationError.AlreadyRotated => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Key already rotated",
                detail: "This key was already replaced. Rotate the replacement instead."),
            _ => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Key is not active",
                detail: "Revoked or expired keys can't be rotated. Create a new key instead."),
        };
    }

    private static async Task<Results<NoContent, NotFound>> RevokeKey(string id, HttpContext http, ApiKeyService keys, CancellationToken ct)
    {
        var caller = http.RequireKey();
        if (!KeyIds.TryParse(id, out var keyId))
        {
            return TypedResults.NotFound();
        }

        return await keys.RevokeAsync(caller.TenantId, keyId, Audit(http, caller), ct) == KeyOperationError.None
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }

    private static async Task<Results<Ok<PolicyResponse>, NotFound>> GetPolicy(HttpContext http, TenantService tenants, CancellationToken ct)
    {
        var tenantId = http.RequireKey().TenantId;
        var tenant = await tenants.GetTenantAsync(tenantId, ct);
        var policy = await tenants.GetPolicyAsync(tenantId, ct);
        return tenant is null || policy is null ? TypedResults.NotFound() : TypedResults.Ok(PolicyResponse.From(tenant, policy));
    }

    private static async Task<Results<Ok<Page<AuditEntryResponse>>, ValidationProblem>> ListAudit(
        HttpContext http, TenantService tenants, int? limit, string? cursor, CancellationToken ct)
    {
        var pageSize = limit ?? 50;
        var errors = new Dictionary<string, string[]>();
        if (pageSize is < 1 or > TenantService.MaxAuditPageSize)
        {
            errors["limit"] = [$"Use a limit between 1 and {TenantService.MaxAuditPageSize}."];
        }

        Guid? before = null;
        if (cursor is not null)
        {
            if (cursor.StartsWith("aud_", StringComparison.Ordinal) && Guid.TryParseExact(cursor.AsSpan(4), "N", out var id))
            {
                before = id;
            }
            else
            {
                errors["cursor"] = ["This cursor is not valid. Use the nextCursor value from a previous page."];
            }
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var rows = await tenants.ListAuditAsync(http.RequireKey().TenantId, pageSize, before, ct);
        var data = rows.Select(AuditEntryResponse.From).ToList();
        return TypedResults.Ok(new Page<AuditEntryResponse>(data, rows.Count == pageSize ? data[^1].Id : null));
    }

    private static AuditContext Audit(HttpContext http, AuthenticatedKey caller) =>
        new(caller.Principal, ClientAddress.Hash(http.Connection.RemoteIpAddress));

    private static ProblemHttpResult TooManyKeys() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Too many active keys",
        detail: "This tenant already has the maximum number of active API keys. Revoke one you no longer use.");
}
