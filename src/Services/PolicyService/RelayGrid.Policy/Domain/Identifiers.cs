using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace RelayGrid.Policy.Domain;

/// <summary>Public key ids look like <c>key_0199f6a0…</c> (32 hex digits), matching the Webhook Service's prefixed ids.</summary>
public static class KeyIds
{
    public const string Prefix = "key_";

    public static string Format(Guid id) => Prefix + id.ToString("N", CultureInfo.InvariantCulture);

    public static bool TryParse(string? value, out Guid id)
    {
        id = Guid.Empty;
        return value is { Length: 36 } && value.StartsWith(Prefix, StringComparison.Ordinal)
            && Guid.TryParseExact(value.AsSpan(Prefix.Length), "N", out id);
    }
}

/// <summary>
/// Client addresses are pseudonymised before they are stored or used as rate-limit keys: a truncated SHA-256 of the
/// address. This is not anonymisation (the IPv4 space can be enumerated), so the hash is treated as personal data too.
/// </summary>
public static class ClientAddress
{
    public static string Hash(IPAddress? address)
    {
        var text = address is null ? "unknown" : (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("relaygrid-client-ip-v1:" + text));
        return Convert.ToHexStringLower(digest.AsSpan(0, 16));
    }
}

/// <summary>
/// UUIDv7 that is strictly increasing within this process (RFC 9562 §6.2, method 1: a 12-bit counter in rand_a).
/// <see cref="Guid.CreateVersion7()"/> is random within a millisecond, which would let audit rows written by one
/// operation (same millisecond) come back in any order. PostgreSQL compares uuids byte-wise, so these sort by time.
/// </summary>
public static class MonotonicUuid
{
    private static readonly Lock Gate = new();
    private static long _lastMs;
    private static int _counter;

    public static Guid NextV7(DateTimeOffset now)
    {
        long ms;
        int counter;
        lock (Gate)
        {
            ms = Math.Max(now.ToUnixTimeMilliseconds(), _lastMs);
            if (ms == _lastMs)
            {
                if (++_counter > 0xFFF)
                {
                    ms = ++_lastMs; // counter exhausted: borrow the next millisecond
                    _counter = 0;
                }
            }
            else
            {
                _lastMs = ms;
                _counter = 0;
            }

            counter = _counter;
        }

        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes[8..]);
        bytes[0] = (byte)(ms >> 40);
        bytes[1] = (byte)(ms >> 32);
        bytes[2] = (byte)(ms >> 24);
        bytes[3] = (byte)(ms >> 16);
        bytes[4] = (byte)(ms >> 8);
        bytes[5] = (byte)ms;
        bytes[6] = (byte)(0x70 | ((counter >> 8) & 0x0F));
        bytes[7] = (byte)counter;
        bytes[8] = (byte)(0x80 | (bytes[8] & 0x3F));
        return new Guid(bytes, bigEndian: true);
    }
}
