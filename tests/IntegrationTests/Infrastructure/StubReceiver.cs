using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>
/// A webhook receiver on a real loopback socket (Kestrel). Each route answers with a scripted sequence of statuses
/// (the last one repeats) and optional delays, and records every request so tests can verify signatures and bodies.
/// </summary>
public sealed class StubReceiver : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentDictionary<string, Script> _scripts = new();

    private StubReceiver(WebApplication app) => _app = app;

    public ConcurrentQueue<ReceivedRequest> Requests { get; } = new();

    public int Port { get; private set; }

    public static async Task<StubReceiver> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        var stub = new StubReceiver(app);
        app.MapPost("/hook/{route}", stub.HandleAsync);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        stub.Port = new Uri(address).Port;
        return stub;
    }

    /// <summary>A localhost URL (allow-listed for plain http in Development) for a new scripted route.</summary>
    public string Route(string name, params int[] statuses) => Route(name, TimeSpan.Zero, statuses);

    public string Route(string name, TimeSpan delayFirst, params int[] statuses)
    {
        _scripts[name] = new Script(new Queue<int>(statuses), delayFirst);
        return $"http://localhost:{Port}/hook/{name}";
    }

    public void SetStatuses(string name, params int[] statuses) => _scripts[name] = new Script(new Queue<int>(statuses), TimeSpan.Zero);

    public IReadOnlyList<ReceivedRequest> For(string name) => Requests.Where(r => r.Route == name).ToList();

    private async Task<IResult> HandleAsync(string route, HttpRequest request)
    {
        using var reader = new StreamReader(request.Body);
        var body = await reader.ReadToEndAsync();
        Requests.Enqueue(new ReceivedRequest(
            route,
            body,
            request.Headers["webhook-id"].ToString(),
            request.Headers["webhook-timestamp"].ToString(),
            request.Headers["webhook-signature"].ToString(),
            request.Headers.UserAgent.ToString(),
            DateTimeOffset.UtcNow));

        if (!_scripts.TryGetValue(route, out var script))
        {
            return Results.StatusCode(404);
        }

        var (status, delay) = script.Next();
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, request.HttpContext.RequestAborted);
        }

        return Results.Text($"stub says {status}", statusCode: status);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private sealed class Script(Queue<int> statuses, TimeSpan delayFirst)
    {
        private readonly object _gate = new();
        private bool _delayed;
        private int _last = 200;

        public (int Status, TimeSpan Delay) Next()
        {
            lock (_gate)
            {
                if (statuses.Count > 0)
                {
                    _last = statuses.Dequeue();
                }

                var delay = !_delayed ? delayFirst : TimeSpan.Zero;
                _delayed = true;
                return (_last, delay);
            }
        }
    }
}

public sealed record ReceivedRequest(string Route, string Body, string WebhookId, string Timestamp, string Signature, string UserAgent, DateTimeOffset ReceivedAt);
