using System.Text.Json;
using Microsoft.Extensions.Options;
using RelayGrid.Policy;
using RelayGrid.Policy.Domain;

namespace RelayGrid.Gateway.Edge;

/// <summary>
/// Public-demo SSRF safeguard (ADR-0009): a tenant whose policy is <c>simulator_only</c> may only register endpoint
/// URLs under <see cref="PolicyOptions.SimulatorBaseUrl"/>. <c>POST /v1/endpoints</c> and <c>PATCH /v1/endpoints/{id}</c>
/// bodies are inspected before forwarding; anything else gets 403.
/// <para>
/// The check reads every top-level property named <c>url</c> case-insensitively, because the Webhook Service binds JSON
/// case-insensitively and takes the last duplicate. Bodies it cannot parse as a JSON object are refused (400) rather
/// than forwarded, so no parser difference can smuggle a URL past the check.
/// </para>
/// </summary>
public sealed class SandboxDestinationGuard(RequestDelegate next, IOptions<PolicyOptions> options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.GetCaller() is not { Key.Policy.AllowedDestinations: AllowedDestinations.SimulatorOnly } || !IsEndpointWrite(context.Request))
        {
            await next(context);
            return;
        }

        context.Request.EnableBuffering();
        JsonDocument document;
        try
        {
            document = await JsonDocument.ParseAsync(context.Request.Body, default, context.RequestAborted);
        }
        catch (JsonException)
        {
            await Problems.WriteAsync(context, StatusCodes.Status400BadRequest, "Request could not be read", "The request body is not valid JSON.");
            return;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                await Problems.WriteAsync(context, StatusCodes.Status400BadRequest, "Request could not be read", "The request body must be a JSON object.");
                return;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("url", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind != JsonValueKind.Null
                    && !IsSimulatorUrl(property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null, options.Value.SimulatorBaseUrl))
                {
                    await Problems.WriteAsync(context, StatusCodes.Status403Forbidden, "Destination not allowed for sandbox tenants",
                        $"Sandbox tenants can only deliver to the RelayGrid Simulator. Use a URL that starts with {options.Value.SimulatorBaseUrl}.",
                        new Dictionary<string, object?> { ["allowedBaseUrl"] = options.Value.SimulatorBaseUrl });
                    return;
                }
            }
        }

        context.Request.Body.Position = 0;
        await next(context);
    }

    private static bool IsEndpointWrite(HttpRequest request)
    {
        var path = (request.Path.Value ?? string.Empty).TrimEnd('/');
        return (HttpMethods.IsPost(request.Method) && path.Equals("/v1/endpoints", StringComparison.OrdinalIgnoreCase))
            || (HttpMethods.IsPatch(request.Method) && path.StartsWith("/v1/endpoints/", StringComparison.OrdinalIgnoreCase) && path.Count(c => c == '/') == 3);
    }

    /// <summary>Same scheme, host and port as the base URL, and a path under its path. No user info.</summary>
    public static bool IsSimulatorUrl(string? candidate, string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var allowed)
            || candidate is null || !Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.Equals(uri.Scheme, allowed.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.IdnHost, allowed.IdnHost, StringComparison.OrdinalIgnoreCase) || uri.Port != allowed.Port)
        {
            return false;
        }

        var basePath = allowed.AbsolutePath.EndsWith('/') ? allowed.AbsolutePath : allowed.AbsolutePath + "/";
        var path = uri.AbsolutePath.EndsWith('/') ? uri.AbsolutePath : uri.AbsolutePath + "/";
        return path.StartsWith(basePath, StringComparison.Ordinal);
    }
}
