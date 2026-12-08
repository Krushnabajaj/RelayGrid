using Microsoft.Extensions.Options;
using RelayGrid.Gateway.Edge;
using RelayGrid.Policy.Domain;
using RelayGrid.Security.Identity;
using Yarp.ReverseProxy.Transforms;
using Yarp.ReverseProxy.Transforms.Builder;

namespace RelayGrid.Gateway.Proxy;

/// <summary>
/// YARP transforms for every forwarded request:
/// <list type="bullet">
/// <item>removes the client's credentials (<c>Authorization</c>, <c>X-Api-Key</c>): services never see API keys;</item>
/// <item>removes any <c>X-RelayGrid-Internal-Token</c>, which only the Job Service may send to the /internal API;</item>
/// <item>adds <c>X-RelayGrid-Identity</c>, a 60-second ES256 JWT whose <c>aud</c> is the cluster's <c>Audience</c> metadata;</item>
/// <item>in Development only, while services still use it, adds <c>X-RelayGrid-Dev-Tenant</c> from the authenticated tenant.</item>
/// </list>
/// Client-supplied identity/dev-tenant headers were already removed by <see cref="CorrelationMiddleware"/>.
/// </summary>
public sealed class IdentityForwarding(InternalIdentityIssuer issuer, IOptions<GatewayOptions> options) : ITransformProvider
{
    public const string AudienceMetadata = "Audience";

    /// <summary>
    /// Only public /v1 routes may be forwarded. Service-to-service APIs (<c>/internal/*</c>) must never be reachable
    /// through the Gateway, so a route outside /v1 is a configuration error and start-up fails.
    /// </summary>
    public void ValidateRoute(TransformRouteValidationContext context)
    {
        var path = context.Route.Match.Path;
        if (path is null || !path.StartsWith("/v1/", StringComparison.OrdinalIgnoreCase))
        {
            context.Errors.Add(new InvalidOperationException($"Route '{context.Route.RouteId}' must match a path under /v1/ (got '{path}'). The Gateway never forwards /internal or other non-public paths."));
        }
    }

    public void ValidateCluster(TransformClusterValidationContext context)
    {
        if (context.Cluster.Metadata?.TryGetValue(AudienceMetadata, out var audience) != true || string.IsNullOrWhiteSpace(audience))
        {
            context.Errors.Add(new InvalidOperationException($"Cluster '{context.Cluster.ClusterId}' needs Metadata.{AudienceMetadata} (the service name used as the identity token's aud)."));
        }
    }

    public void Apply(TransformBuilderContext context)
    {
        var audience = context.Cluster?.Metadata?.GetValueOrDefault(AudienceMetadata);
        context.AddRequestHeaderRemove("Authorization");
        context.AddRequestHeaderRemove(GatewayHeaders.ApiKey);
        context.AddRequestHeaderRemove(GatewayHeaders.Identity);
        context.AddRequestHeaderRemove(GatewayHeaders.DevTenant);
        context.AddRequestHeaderRemove(GatewayHeaders.InternalToken);
        context.AddRequestTransform(transform =>
        {
            if (transform.HttpContext.GetCaller() is not { } caller || audience is null)
            {
                // Unreachable for /v1 routes (the authentication middleware runs first); never forward unauthenticated.
                throw new InvalidOperationException("Refusing to forward a request without an authenticated caller.");
            }

            var key = caller.Key;
            var identity = new InternalIdentity(
                key.TenantId,
                key.Principal,
                key.Scopes,
                key.TenantKind == TenantKind.Sandbox ? InternalIdentity.SandboxTenant : InternalIdentity.StandardTenant);
            transform.ProxyRequest.Headers.TryAddWithoutValidation(GatewayHeaders.Identity, issuer.Issue(identity, audience));
            if (options.Value.ForwardDevTenantHeader)
            {
                transform.ProxyRequest.Headers.TryAddWithoutValidation(GatewayHeaders.DevTenant, key.TenantId.ToString());
            }

            return ValueTask.CompletedTask;
        });
    }
}
