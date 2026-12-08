using RelayGrid.Policy.Services;

namespace RelayGrid.Gateway.Edge;

/// <summary>The authenticated caller of the current request.</summary>
public sealed record GatewayCaller(AuthenticatedKey Key, RouteRequirement Requirement);

public static class GatewayCallerExtensions
{
    public static GatewayCaller? GetCaller(this HttpContext context) => context.Features.Get<GatewayCaller>();

    /// <summary>For endpoints behind the authentication middleware, where a caller always exists.</summary>
    public static AuthenticatedKey RequireKey(this HttpContext context) =>
        context.GetCaller()?.Key ?? throw new InvalidOperationException("No authenticated caller; is the route listed in RouteScopes?");
}

/// <summary>
/// Authenticates every /v1 request except the anonymous ones in <see cref="RouteScopes"/>. The key is read from
/// <c>Authorization: Bearer rg_…</c> or <c>X-Api-Key</c>.
/// <list type="bullet">
/// <item>Missing or invalid key: 401 Problem Details with <c>WWW-Authenticate: Bearer</c> (RFC 6750 §3).</item>
/// <item>Valid key without the route's scope: 403 with <c>error="insufficient_scope"</c>.</item>
/// <item>Unknown /v1 route, or anything under /internal: 404 (deny by default).</item>
/// </list>
/// </summary>
public sealed class ApiKeyAuthenticationMiddleware(RequestDelegate next, ApiKeyAuthenticator authenticator, ILogger<ApiKeyAuthenticationMiddleware> logger)
{
    public const string Realm = "RelayGrid";

    public async Task InvokeAsync(HttpContext context)
    {
        // Service-to-service APIs are never served or forwarded here, whatever the routing config says.
        if (context.Request.Path.StartsWithSegments("/internal", StringComparison.OrdinalIgnoreCase))
        {
            await Problems.WriteAsync(context, StatusCodes.Status404NotFound, "Not found", "There is no RelayGrid API at this path and method.");
            return;
        }

        if (!context.Request.Path.StartsWithSegments("/v1", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var requirement = RouteScopes.Resolve(context.Request.Method, context.Request.Path);
        if (requirement is null)
        {
            await Problems.WriteAsync(context, StatusCodes.Status404NotFound, "Not found", "There is no RelayGrid API at this path and method.");
            return;
        }

        if (requirement.Anonymous)
        {
            await next(context);
            return;
        }

        var (presented, headerError) = ReadKey(context.Request);
        if (headerError is not null)
        {
            await ChallengeAsync(context, "invalid_request", headerError);
            return;
        }

        if (presented is null)
        {
            context.Response.Headers.WWWAuthenticate = $"Bearer realm=\"{Realm}\"";
            await Problems.WriteAsync(context, StatusCodes.Status401Unauthorized, "Authentication required",
                "Send your API key as 'Authorization: Bearer rg_…' or in the X-Api-Key header. Create a sandbox with POST /v1/sandbox to get one.");
            return;
        }

        var result = await authenticator.AuthenticateAsync(presented, context.RequestAborted);
        if (result.Key is not { } key)
        {
            // Only the failure kind is logged, never the presented value.
            logger.LogInformation("API key rejected: {Failure}", result.Failure);
            await ChallengeAsync(context, "invalid_token", result.Failure switch
            {
                AuthenticationFailure.Revoked => "This API key was revoked.",
                AuthenticationFailure.Expired => "This API key has expired. Use the key that replaced it.",
                AuthenticationFailure.TenantInactive => "This tenant has expired or is disabled.",
                _ => "The API key is not valid.",
            });
            return;
        }

        context.Features.Set(new GatewayCaller(key, requirement));
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["TenantId"] = key.TenantId, ["KeyId"] = key.Principal });
        if (requirement.Scope is { } scopeName && !key.HasScope(scopeName))
        {
            context.Response.Headers.WWWAuthenticate = $"Bearer realm=\"{Realm}\", error=\"insufficient_scope\", scope=\"{scopeName}\"";
            await Problems.WriteAsync(context, StatusCodes.Status403Forbidden, "Insufficient scope",
                $"This API key does not have the '{scopeName}' scope required for {context.Request.Method} {context.Request.Path}.");
            return;
        }

        await next(context);
    }

    private static (string? Key, string? Error) ReadKey(HttpRequest request)
    {
        string? bearer = null;
        var authorization = request.Headers.Authorization.ToString();
        if (authorization.Length > 0)
        {
            if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return (null, "Use the Bearer scheme: 'Authorization: Bearer rg_…'.");
            }

            bearer = authorization["Bearer ".Length..].Trim();
        }

        var header = request.Headers[GatewayHeaders.ApiKey].ToString();
        var apiKey = header.Length > 0 ? header.Trim() : null;
        if (bearer is not null && apiKey is not null && !string.Equals(bearer, apiKey, StringComparison.Ordinal))
        {
            return (null, "Send the API key in one header only.");
        }

        return (bearer ?? apiKey, null);
    }

    private static Task ChallengeAsync(HttpContext context, string error, string description)
    {
        context.Response.Headers.WWWAuthenticate = $"Bearer realm=\"{Realm}\", error=\"{error}\", error_description=\"{description}\"";
        return Problems.WriteAsync(context, StatusCodes.Status401Unauthorized, "Authentication failed", description);
    }
}
