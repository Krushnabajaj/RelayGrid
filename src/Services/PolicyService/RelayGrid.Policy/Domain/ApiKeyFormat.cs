using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace RelayGrid.Policy.Domain;

/// <summary>A freshly generated key. <see cref="Plaintext"/> is shown to the caller once and never stored.</summary>
public sealed record GeneratedApiKey(string Plaintext, string Prefix, byte[] SecretHash);

/// <summary>
/// API key format (ADR-0008): <c>rg_&lt;prefix&gt;_&lt;secret&gt;</c>.
/// <list type="bullet">
/// <item><c>prefix</c>: 12 random base32 characters (lower-case RFC 4648 alphabet). Public: stored in clear, indexed, shown in listings.</item>
/// <item><c>secret</c>: 32 random bytes, base64url without padding (43 characters). Only its SHA-256 is stored.</item>
/// </list>
/// A fast hash is enough because the secret has 256 bits of entropy; comparison is constant-time.
/// </summary>
public static class ApiKeyFormat
{
    public const string Marker = "rg_";
    public const int PrefixLength = 12;
    public const int SecretBytes = 32;
    public const int SecretLength = 43; // base64url of 32 bytes, unpadded
    public const int TotalLength = 3 + PrefixLength + 1 + SecretLength;

    private const string Base32Alphabet = "abcdefghijklmnopqrstuvwxyz234567";

    public static GeneratedApiKey Generate()
    {
        var prefix = RandomNumberGenerator.GetString(Base32Alphabet, PrefixLength);
        Span<byte> secretBytes = stackalloc byte[SecretBytes];
        RandomNumberGenerator.Fill(secretBytes);
        var secret = Base64Url.EncodeToString(secretBytes);
        CryptographicOperations.ZeroMemory(secretBytes);
        return new GeneratedApiKey($"{Marker}{prefix}_{secret}", prefix, HashSecret(secret));
    }

    /// <summary>Splits a presented key into prefix and secret. Purely syntactic: it never touches storage.</summary>
    public static bool TryParse(string? value, out string prefix, out string secret)
    {
        prefix = string.Empty;
        secret = string.Empty;
        if (value is null || value.Length != TotalLength || !value.StartsWith(Marker, StringComparison.Ordinal) || value[3 + PrefixLength] != '_')
        {
            return false;
        }

        var p = value.AsSpan(3, PrefixLength);
        var s = value.AsSpan(3 + PrefixLength + 1);
        if (p.ContainsAnyExcept(Base32Alphabet) || !IsBase64Url(s))
        {
            return false;
        }

        prefix = p.ToString();
        secret = s.ToString();
        return true;
    }

    /// <summary>True when the text looks like a RelayGrid key prefix (for routes and log hygiene checks).</summary>
    public static bool IsValidPrefix(string? value) =>
        value is { Length: PrefixLength } && !value.AsSpan().ContainsAnyExcept(Base32Alphabet);

    public static byte[] HashSecret(string secret) => SHA256.HashData(Encoding.ASCII.GetBytes(secret));

    /// <summary>Constant-time comparison of the presented secret's hash with the stored hash.</summary>
    public static bool Verify(string secret, byte[] storedHash)
    {
        var presented = HashSecret(secret);
        return CryptographicOperations.FixedTimeEquals(presented, storedHash);
    }

    private static bool IsBase64Url(ReadOnlySpan<char> s)
    {
        foreach (var c in s)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }
}
