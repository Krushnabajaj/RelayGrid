using System.Net;
using RelayGrid.Outbound;

namespace RelayGrid.WebhookService.Domain;

public sealed class EndpointUrlPolicyOptions
{
    /// <summary>Hosts that may use plain http and skip the local-address checks. Development only (e.g. the local simulator).</summary>
    public List<string> AllowInsecureHosts { get; init; } = [];

    /// <summary>Ports allowed for normal (https) endpoints. Empty means the defaults 443 and 8443.</summary>
    public List<int> AllowedPorts { get; init; } = [];
}

/// <summary>
/// Validates endpoint URLs when they are registered, so users get clear feedback early.
/// It inspects the URL only and does not resolve DNS: a public hostname that resolves to a private
/// address is caught by the connect-time guard in the delivery client (SECURITY.md §5, M3).
/// </summary>
public sealed class EndpointUrlPolicy(EndpointUrlPolicyOptions options)
{
    public const int MaxLength = 2048;
    private static readonly int[] DefaultPorts = [443, 8443];

    private readonly HashSet<string> _insecureHosts = new(options.AllowInsecureHosts, StringComparer.OrdinalIgnoreCase);
    private readonly int[] _allowedPorts = options.AllowedPorts.Count > 0 ? [.. options.AllowedPorts] : DefaultPorts;

    /// <returns>A user-facing error message, or <c>null</c> when the URL is acceptable.</returns>
    public string? Validate(string? value, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Enter the endpoint URL.";
        }

        if (value.Length > MaxLength)
        {
            return $"The URL must be at most {MaxLength} characters.";
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed) || (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp))
        {
            return "Enter an absolute https URL, for example https://api.example.com/hooks.";
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            return "Remove the username and password from the URL. RelayGrid signs each request instead.";
        }

        if (!string.IsNullOrEmpty(parsed.Fragment))
        {
            return "Remove the #fragment. Fragments are never sent to the server.";
        }

        var host = parsed.IdnHost;
        var insecureAllowed = _insecureHosts.Contains(host);

        if (parsed.Scheme == Uri.UriSchemeHttp && !insecureAllowed)
        {
            return "Use https://. Plain http is only allowed for configured development hosts.";
        }

        if (!insecureAllowed)
        {
            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
            {
                return "This address points to the local machine. Use a public https URL.";
            }

            if (IPAddress.TryParse(parsed.DnsSafeHost, out var ip) && BlockedAddressRanges.IsBlocked(ip))
            {
                return "This address is private or reserved. Use a public https URL.";
            }

            if (!_allowedPorts.Contains(parsed.Port))
            {
                return $"Use port {string.Join(" or ", _allowedPorts)}.";
            }
        }

        uri = parsed;
        return null;
    }
}
