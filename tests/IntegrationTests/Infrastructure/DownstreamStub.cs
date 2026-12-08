using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

[assembly: AssemblyFixture(typeof(RelayGrid.IntegrationTests.Infrastructure.DownstreamStub))]

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>A request as the downstream service saw it.</summary>
public sealed record ForwardedRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body)
{
    public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
}

/// <summary>
/// A minimal HTTP app on a real port that stands in for the Webhook Service, Simulator and Job Service behind the
/// Gateway. It records every request (headers and body) and answers 202 to POST and 200 otherwise, or the status in
/// <c>X-Stub-Status</c> if the client sent one. Tests find their own request by correlation id.
/// </summary>
public sealed class DownstreamStub : IAsyncLifetime
{
    public const string StatusHeader = "X-Stub-Status";

    private readonly ConcurrentQueue<ForwardedRequest> _received = new();
    private WebApplication? _app;

    public string BaseUrl { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();
        _app.Run(async context =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync(context.RequestAborted);
            var headers = context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            _received.Enqueue(new ForwardedRequest(context.Request.Method, context.Request.Path + context.Request.QueryString, headers, body));

            context.Response.StatusCode = int.TryParse(context.Request.Headers[StatusHeader], out var status)
                ? status
                : HttpMethods.IsPost(context.Request.Method) ? StatusCodes.Status202Accepted : StatusCodes.Status200OK;
            await context.Response.WriteAsJsonAsync(new { stub = true, path = context.Request.Path.Value }, context.RequestAborted);
        });
        await _app.StartAsync();
        BaseUrl = _app.Urls.First();
    }

    /// <summary>All requests that carried <paramref name="correlationId"/>.</summary>
    public IReadOnlyList<ForwardedRequest> ReceivedWith(string correlationId) =>
        [.. _received.Where(r => r.Header("X-Correlation-Id") == correlationId)];

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }
}
