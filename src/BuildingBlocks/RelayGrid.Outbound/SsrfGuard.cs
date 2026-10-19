using System.Net;
using System.Net.Sockets;

namespace RelayGrid.Outbound;

public sealed class OutboundOptions
{
    public const string Section = "Outbound";

    /// <summary>Hosts exempt from the address checks and allowed over plain http (Development only, e.g. the local simulator).</summary>
    public List<string> AllowInsecureHosts { get; init; } = [];

    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Bytes of response body read at most (the rest is discarded).</summary>
    public int MaxResponseBytes { get; set; } = 64 * 1024;
}

/// <summary>Thrown when a destination resolves only to blocked addresses. Delivery treats this as non-retryable.</summary>
public sealed class DestinationBlockedException(string host, IReadOnlyList<IPAddress> addresses)
    : HttpRequestException($"Destination '{host}' resolves to a private or reserved address ({string.Join(", ", addresses)}); RelayGrid does not deliver there.")
{
    public string Host { get; } = host;
}

/// <summary>
/// SSRF protection enforced where it can't be bypassed: in the socket connect step, after DNS resolution. This
/// defeats DNS rebinding (a hostname that resolved to a public IP at registration and a private one now) and
/// covers every redirect-free request made through the handler (SECURITY.md §5).
/// </summary>
public static class SsrfGuard
{
    public static SocketsHttpHandler CreateHandler(OutboundOptions options, Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null)
    {
        var insecure = new HashSet<string>(options.AllowInsecureHosts, StringComparer.OrdinalIgnoreCase);
        resolver ??= (host, ct) => Dns.GetHostAddressesAsync(host, ct);
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,   // a redirect could point anywhere; 3xx is a delivery failure instead
            UseCookies = false,
            UseProxy = false,
            ConnectTimeout = options.ConnectTimeout,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2), // pick up DNS changes; each new connection is re-checked
            AutomaticDecompression = DecompressionMethods.None,
            ConnectCallback = async (context, ct) =>
            {
                var host = context.DnsEndPoint.Host;
                var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await resolver(host, ct);
                var allowed = insecure.Contains(host) ? addresses : addresses.Where(a => !BlockedAddressRanges.IsBlocked(a)).ToArray();
                if (allowed.Length == 0)
                {
                    throw new DestinationBlockedException(host, addresses);
                }

                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
    }

    /// <summary>Plain http is only for allow-listed development hosts.</summary>
    public static bool IsSchemeAllowed(Uri url, OutboundOptions options) =>
        url.Scheme == Uri.UriSchemeHttps
        || (url.Scheme == Uri.UriSchemeHttp && options.AllowInsecureHosts.Contains(url.Host, StringComparer.OrdinalIgnoreCase));
}
