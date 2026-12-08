using Microsoft.AspNetCore.Http.Features;

namespace RelayGrid.Gateway.Edge;

/// <summary>
/// Caps /v1 request bodies at the edge (SECURITY.md §6), before anything is forwarded: 256 KB for event ingestion
/// (or the tenant's lower <c>max_payload_bytes</c>), 16 KB for everything else. A declared Content-Length over the
/// limit gets 413 at once; chunked bodies are cut off by Kestrel's per-request limit and a counting stream, and
/// <see cref="ProxyErrors"/> turns that into 413 for proxied routes.
/// </summary>
public sealed class BodyLimitMiddleware(RequestDelegate next)
{
    public const long EventBytes = 256 * 1024;
    public const long ManagementBytes = 16 * 1024;
    public const string ItemKey = "RelayGrid.Gateway.BodyLimit";

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/v1", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var limit = LimitFor(context);
        context.Items[ItemKey] = limit;
        if (context.Request.ContentLength > limit)
        {
            await Problems.WriteAsync(context, StatusCodes.Status413PayloadTooLarge, "Request body too large", $"The limit for this API is {limit} bytes.");
            return;
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
        {
            feature.MaxRequestBodySize = limit;
        }

        context.Request.Body = new LimitedReadStream(context.Request.Body, limit);
        await next(context);
    }

    public static long LimitFor(HttpContext context)
    {
        if (context.GetCaller() is { Requirement.IsEventIngestion: true } caller)
        {
            return Math.Min(EventBytes, Math.Max(1, caller.Key.Policy.MaxPayloadBytes));
        }

        return ManagementBytes;
    }

    private sealed class LimitedReadStream(Stream inner, long limit) : Stream
    {
        private long _bytesRead;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _bytesRead;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) => Count(inner.Read(buffer));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Count(await inner.ReadAsync(buffer, cancellationToken));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private int Count(int read)
        {
            _bytesRead += read;
            if (_bytesRead > limit)
            {
                throw new BadHttpRequestException($"Request body exceeds {limit} bytes.", StatusCodes.Status413PayloadTooLarge);
            }

            return read;
        }
    }
}
