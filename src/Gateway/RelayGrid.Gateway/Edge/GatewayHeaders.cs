using RelayGrid.Security.Identity;

namespace RelayGrid.Gateway.Edge;

public static class GatewayHeaders
{
    public const string CorrelationId = "X-Correlation-Id";
    public const string ApiKey = "X-Api-Key";

    /// <summary>The Webhook Service's development-only tenant header (SECURITY.md §11).</summary>
    public const string DevTenant = "X-RelayGrid-Dev-Tenant";

    public const string Identity = InternalIdentityDefaults.HeaderName;

    /// <summary>The Job Service's credential for the Webhook Service's /internal API. Never accepted from or sent by the Gateway.</summary>
    public const string InternalToken = "X-RelayGrid-Internal-Token";

    /// <summary>Headers only the Gateway (or service-to-service calls) may set. Client copies are discarded on arrival.</summary>
    public static readonly string[] Reserved = [DevTenant, Identity, InternalToken];
}

/// <summary>
/// First middleware: drops client-supplied internal headers (so nothing downstream, or in the Gateway, can be fooled
/// by them) and assigns the correlation id: the client's <c>X-Correlation-Id</c> if it is a sane token, otherwise a new
/// one. The id is forwarded to services, echoed on the response and attached to every log line of the request.
/// </summary>
public sealed class CorrelationMiddleware(RequestDelegate next, ILogger<CorrelationMiddleware> logger)
{
    public const int MaxLength = 128;

    public async Task InvokeAsync(HttpContext context)
    {
        foreach (var name in GatewayHeaders.Reserved)
        {
            context.Request.Headers.Remove(name);
        }

        var incoming = context.Request.Headers[GatewayHeaders.CorrelationId].ToString();
        var id = IsAcceptable(incoming) ? incoming : Guid.CreateVersion7().ToString("N");
        context.Request.Headers[GatewayHeaders.CorrelationId] = id;
        context.TraceIdentifier = id;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[GatewayHeaders.CorrelationId] = id;
            return Task.CompletedTask;
        });

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id }))
        {
            await next(context);
        }
    }

    internal static bool IsAcceptable(string value) =>
        value.Length is > 0 and <= MaxLength && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}
