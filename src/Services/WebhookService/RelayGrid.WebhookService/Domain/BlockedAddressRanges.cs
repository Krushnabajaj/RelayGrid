using System.Net;
using System.Net.Sockets;

namespace RelayGrid.WebhookService.Domain;

/// <summary>
/// Private, loopback, link-local (incl. cloud metadata 169.254.169.254), shared, documentation,
/// multicast and reserved ranges that RelayGrid must never deliver to (SECURITY.md §5).
/// Used for early feedback at endpoint registration; the enforcing check happens at connect time
/// in the delivery HttpClient (M3), where this type moves to RelayGrid.Security.
/// </summary>
public static class BlockedAddressRanges
{
    private static readonly Range[] V4 = Parse(
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12",
        "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15",
        "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4");

    private static readonly Range[] V6 = Parse(
        "::/96",            // unspecified, loopback, deprecated IPv4-compatible
        "64:ff9b::/96", "64:ff9b:1::/48", // NAT64 (can embed private IPv4)
        "100::/64",         // discard-only
        "2001::/32",        // Teredo
        "2001:db8::/32",    // documentation
        "2002::/16",        // 6to4 (can embed private IPv4)
        "fc00::/7",         // unique local
        "fe80::/10",        // link-local
        "fec0::/10",        // deprecated site-local
        "ff00::/8");        // multicast

    public static bool IsBlocked(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        var ranges = address.AddressFamily == AddressFamily.InterNetwork ? V4 : V6;
        foreach (var range in ranges)
        {
            if (range.Contains(bytes))
            {
                return true;
            }
        }

        return false;
    }

    private static Range[] Parse(params string[] cidrs) => cidrs.Select(c =>
    {
        var parts = c.Split('/');
        return new Range(IPAddress.Parse(parts[0]).GetAddressBytes(), int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
    }).ToArray();

    private readonly record struct Range(byte[] Prefix, int Bits)
    {
        public bool Contains(byte[] address)
        {
            if (address.Length != Prefix.Length)
            {
                return false;
            }

            var fullBytes = Bits / 8;
            for (var i = 0; i < fullBytes; i++)
            {
                if (address[i] != Prefix[i])
                {
                    return false;
                }
            }

            var remainingBits = Bits % 8;
            if (remainingBits == 0)
            {
                return true;
            }

            var mask = (byte)(0xFF << (8 - remainingBits));
            return (address[fullBytes] & mask) == (Prefix[fullBytes] & mask);
        }
    }
}
