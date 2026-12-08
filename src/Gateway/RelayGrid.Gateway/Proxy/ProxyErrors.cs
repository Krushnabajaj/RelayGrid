using Yarp.ReverseProxy.Forwarder;

namespace RelayGrid.Gateway.Proxy;

/// <summary>
/// Gives proxy failures honest status codes. YARP reports a client body that broke the size limit as a generic 400;
/// this restores 413. Upstream connection failures stay 502/503/504; the status-code-pages middleware then writes
/// Problem Details for them.
/// </summary>
public static class ProxyErrors
{
    public static async Task InvokeAsync(HttpContext context, Func<Task> next)
    {
        await next();
        if (context.Response.HasStarted || context.GetForwarderErrorFeature() is not { } error)
        {
            return;
        }

        if (error.Exception is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge }
            || error.Exception?.InnerException is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        }

        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("RelayGrid.Gateway.Proxy")
            .LogWarning("Forwarding {Method} {Path} failed: {Error}", context.Request.Method, context.Request.Path, error.Error);
    }
}
