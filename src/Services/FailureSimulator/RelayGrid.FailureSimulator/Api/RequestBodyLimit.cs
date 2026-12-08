using Microsoft.AspNetCore.Http.Features;

namespace RelayGrid.FailureSimulator.Api;

/// <summary>
/// Caps request bodies (SECURITY.md §6, "bounded request sizes"): 512 KB for received webhooks under /hooks, 16 KB for
/// the management API under /v1. A declared Content-Length over the limit gets 413 immediately. Bodies without one
/// (chunked) are wrapped in a stream that fails with 413 as soon as the limit is crossed, so the guarantee doesn't
/// depend on the host. Same mechanism as the Webhook Service.
/// </summary>
internal static class RequestBodyLimit
{
    public const long ManagementApiBytes = 16 * 1024;
    public const string ItemKey = "RelayGrid.RequestBodyLimit";

    public static long For(HttpRequest request) =>
        request.Path.StartsWithSegments(HooksApi.PathPrefix, StringComparison.OrdinalIgnoreCase)
            ? HooksApi.MaxBodyBytes
            : ManagementApiBytes;

    public static IApplicationBuilder UseRequestBodyLimit(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/v1", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.StartsWithSegments(HooksApi.PathPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var limit = For(context.Request);
            context.Items[ItemKey] = limit;
            if (context.Request.ContentLength > limit)
            {
                await TypedResults.Problem(
                        statusCode: StatusCodes.Status413PayloadTooLarge,
                        title: "Request body too large",
                        detail: $"The limit for this API is {limit} bytes.")
                    .ExecuteAsync(context);
                return;
            }

            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
            {
                feature.MaxRequestBodySize = limit;
            }

            context.Request.Body = new LimitedReadStream(context.Request.Body, limit);
        }

        await next(context);
    });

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
