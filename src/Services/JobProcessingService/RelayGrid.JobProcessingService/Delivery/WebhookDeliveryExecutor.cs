using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RelayGrid.Contracts;
using RelayGrid.JobProcessingService.Domain;
using RelayGrid.Outbound;

namespace RelayGrid.JobProcessingService.Delivery;

/// <summary>Performs one attempt of a job. Never throws for delivery failures: they become an <see cref="AttemptResult"/>.</summary>
public interface IDeliveryExecutor
{
    Task<AttemptResult> ExecuteAsync(Job job, CancellationToken ct);
}

/// <summary>
/// One webhook delivery attempt:
/// <list type="number">
/// <item>Fetch the dispatch spec from the Webhook Service (fresh URL, payload, enabled flag, signing secrets).</item>
/// <item>Build the Standard Webhooks request: the envelope <c>{id, type, occurredAt, data}</c>, with the payload inserted verbatim.</item>
/// <item>Send it through the SSRF-guarded client, with the endpoint's timeout, no redirects, and a capped response read.</item>
/// <item>Classify the result (ARCHITECTURE.md §9.1).</item>
/// </list>
/// </summary>
public sealed class WebhookDeliveryExecutor(
    IHttpClientFactory httpClients, IOptions<OutboundOptions> outbound, TimeProvider clock, ILogger<WebhookDeliveryExecutor> logger) : IDeliveryExecutor
{
    public const string DispatchClient = "webhook-internal";
    public const string DeliveryClient = "webhook-delivery";
    public const string UserAgent = "RelayGrid-Webhooks/1.0";
    private const int SnippetBytes = 2048;

    public async Task<AttemptResult> ExecuteAsync(Job job, CancellationToken ct)
    {
        var spec = await FetchSpecAsync(job, ct);
        if (spec.Result is { } early)
        {
            return early;
        }

        var dispatch = spec.Spec!;
        if (!dispatch.EndpointActive)
        {
            return new AttemptResult(AttemptDisposition.NonRetryable, null, "endpoint_disabled", "The endpoint is disabled or deleted. Enable it and replay the delivery.", null, TimeSpan.Zero);
        }

        if (!Uri.TryCreate(dispatch.Url, UriKind.Absolute, out var url) || !SsrfGuard.IsSchemeAllowed(url, outbound.Value))
        {
            return new AttemptResult(AttemptDisposition.Blocked, null, "insecure_destination", $"Refusing to deliver to '{dispatch.Url}': only https is allowed.", null, TimeSpan.Zero);
        }

        var body = BuildBody(dispatch);
        var messageId = $"dlv_{dispatch.DeliveryId:N}";
        var timestamp = clock.GetUtcNow().ToUnixTimeSeconds();
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        request.Headers.TryAddWithoutValidation(StandardWebhooks.IdHeader, messageId);
        request.Headers.TryAddWithoutValidation(StandardWebhooks.TimestampHeader, timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation(StandardWebhooks.SignatureHeader, StandardWebhooks.SignatureHeaderValue(dispatch.SigningSecrets, messageId, timestamp, body));
        request.Headers.TryAddWithoutValidation("X-RelayGrid-Attempt", job.AttemptCount.ToString(System.Globalization.CultureInfo.InvariantCulture));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(dispatch.TimeoutMs));
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var response = await httpClients.CreateClient(DeliveryClient).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var snippet = await ReadSnippetAsync(response, timeout.Token);
            return AttemptResult.FromStatus(response.StatusCode, response.Headers.RetryAfter, clock.GetUtcNow(), snippet, stopwatch.Elapsed);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // shutdown: the dispatcher records an unknown outcome
        }
        catch (OperationCanceledException)
        {
            return new AttemptResult(AttemptDisposition.Retryable, null, "timeout", $"No response within {dispatch.TimeoutMs} ms.", null, stopwatch.Elapsed);
        }
        catch (HttpRequestException ex) when (ex is DestinationBlockedException || ex.InnerException is DestinationBlockedException)
        {
            var blocked = ex as DestinationBlockedException ?? (DestinationBlockedException)ex.InnerException!;
            logger.LogWarning("Blocked delivery {DeliveryId} to {Host}: resolves to a private or reserved address", dispatch.DeliveryId, blocked.Host);
            return new AttemptResult(AttemptDisposition.Blocked, null, "destination_blocked", blocked.Message, null, stopwatch.Elapsed);
        }
        catch (HttpRequestException ex)
        {
            var kind = ex.HttpRequestError switch
            {
                HttpRequestError.NameResolutionError => "dns_failure",
                HttpRequestError.ConnectionError => "connection_failed",
                HttpRequestError.SecureConnectionError => "tls_error",
                _ => "network_error",
            };
            return new AttemptResult(AttemptDisposition.Retryable, null, kind, ex.Message, null, stopwatch.Elapsed);
        }
    }

    /// <summary>The body receivers get; the stored payload is spliced in byte-for-byte (not re-serialised).</summary>
    internal static byte[] BuildBody(DeliveryDispatchSpecV1 spec)
    {
        var envelope = new StringBuilder()
            .Append("{\"id\":").Append(JsonSerializer.Serialize($"evt_{spec.EventId:N}"))
            .Append(",\"type\":").Append(JsonSerializer.Serialize(spec.EventType))
            .Append(",\"occurredAt\":").Append(JsonSerializer.Serialize(spec.OccurredAt))
            .Append(",\"data\":").Append(spec.Payload)
            .Append('}');
        return Encoding.UTF8.GetBytes(envelope.ToString());
    }

    private async Task<(DeliveryDispatchSpecV1? Spec, AttemptResult? Result)> FetchSpecAsync(Job job, CancellationToken ct)
    {
        try
        {
            using var response = await httpClients.CreateClient(DispatchClient).GetAsync(DeliveryDispatchSpecV1.Path(job.DeliveryId, job.ReplayGeneration), ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict)
            {
                return (null, AttemptResult.Abandon(response.StatusCode == HttpStatusCode.NotFound ? "delivery_not_found" : "delivery_finished"));
            }

            if (!response.IsSuccessStatusCode)
            {
                return (null, AttemptResult.Deferred("dispatch_unavailable", $"Webhook Service answered {(int)response.StatusCode} for the dispatch spec."));
            }

            return (await response.Content.ReadFromJsonAsync<DeliveryDispatchSpecV1>(MessageJson.Options, ct), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return (null, AttemptResult.Deferred("dispatch_unavailable", $"Webhook Service unreachable: {ex.Message}"));
        }
    }

    private static async Task<string?> ReadSnippetAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[SnippetBytes];
        var read = 0;
        int n;
        while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), ct)) > 0)
        {
            read += n;
        }

        // The rest of the body is not read: a huge or endless response can't tie up the worker.
        return read == 0 ? null : Encoding.UTF8.GetString(buffer, 0, read);
    }
}
