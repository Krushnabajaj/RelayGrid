using System.Security.Cryptography;
using System.Text.RegularExpressions;
using RelayGrid.Policy.Domain;

namespace RelayGrid.UnitTests.Gateway;

public sealed partial class ApiKeyFormatTests
{
    [GeneratedRegex("^rg_[a-z2-7]{12}_[A-Za-z0-9_-]{43}$")]
    private static partial Regex KeyPattern();

    [Fact]
    public void Generated_keys_have_the_documented_format()
    {
        var key = ApiKeyFormat.Generate();

        Assert.Matches(KeyPattern(), key.Plaintext);
        Assert.Equal(ApiKeyFormat.TotalLength, key.Plaintext.Length);
        Assert.Equal(key.Plaintext.Substring(3, 12), key.Prefix);
        Assert.Equal(32, key.SecretHash.Length);
    }

    [Fact]
    public void Only_the_sha256_of_the_secret_part_is_kept()
    {
        var key = ApiKeyFormat.Generate();
        var secret = key.Plaintext[16..];

        Assert.Equal(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(secret)), key.SecretHash);
        Assert.DoesNotContain(secret, Convert.ToBase64String(key.SecretHash), StringComparison.Ordinal);
    }

    [Fact]
    public void Generated_keys_do_not_repeat()
    {
        var keys = Enumerable.Range(0, 2000).Select(_ => ApiKeyFormat.Generate()).ToList();

        Assert.Equal(keys.Count, keys.Select(k => k.Prefix).Distinct().Count());
        Assert.Equal(keys.Count, keys.Select(k => k.Plaintext).Distinct().Count());
    }

    [Fact]
    public void Secrets_use_32_random_bytes()
    {
        var key = ApiKeyFormat.Generate();

        Assert.Equal(32, System.Buffers.Text.Base64Url.DecodeFromChars(key.Plaintext.AsSpan(16)).Length);
    }

    [Fact]
    public void Parse_round_trips_and_verify_accepts_the_right_secret()
    {
        var key = ApiKeyFormat.Generate();

        Assert.True(ApiKeyFormat.TryParse(key.Plaintext, out var prefix, out var secret));
        Assert.Equal(key.Prefix, prefix);
        Assert.True(ApiKeyFormat.Verify(secret, key.SecretHash));
    }

    [Fact]
    public void Verify_rejects_a_different_secret_with_the_same_prefix()
    {
        var key = ApiKeyFormat.Generate();
        var other = ApiKeyFormat.Generate();

        Assert.False(ApiKeyFormat.Verify(other.Plaintext[16..], key.SecretHash));
        // One flipped character is enough to fail.
        var secret = key.Plaintext[16..];
        var tampered = (secret[0] == 'A' ? 'B' : 'A') + secret[1..];
        Assert.False(ApiKeyFormat.Verify(tampered, key.SecretHash));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("rg_")]
    [InlineData("sk_abcdefghijkl_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // wrong marker
    [InlineData("rg_ABCDEFGHIJKL_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // upper-case prefix
    [InlineData("rg_abcdefghijk1_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // '1' is not base32
    [InlineData("rg_abcdefghijkl-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // wrong separator
    [InlineData("rg_abcdefghijkl_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // secret too short
    [InlineData("rg_abcdefghijkl_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // secret too long
    [InlineData("rg_abcdefghijkl_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA+")] // '+' is not base64url
    [InlineData("rg_abcdefghijkl_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA ")] // whitespace
    public void Parse_rejects_malformed_keys(string? value)
    {
        Assert.False(ApiKeyFormat.TryParse(value, out _, out _));
    }

    [Fact]
    public void Secrets_may_contain_underscores_without_confusing_the_parser()
    {
        const string value = "rg_abcdefghijkl_A_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA_";

        Assert.True(ApiKeyFormat.TryParse(value, out var prefix, out var secret));
        Assert.Equal("abcdefghijkl", prefix);
        Assert.Equal("A_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA_", secret);
    }

    [Theory]
    [InlineData("key_0199f6a0000070008000000000000001", true)]
    [InlineData("key_0199F6A0000070008000000000000001", true)]
    [InlineData("ep_0199f6a0000070008000000000000001", false)]
    [InlineData("key_0199f6a0-0000-7000-8000-000000000001", false)]
    [InlineData("key_", false)]
    public void Key_ids_parse_only_in_their_public_form(string value, bool valid)
    {
        Assert.Equal(valid, KeyIds.TryParse(value, out _));
    }
}

public sealed class MonotonicUuidTests
{
    [Fact]
    public void Ids_from_the_same_millisecond_are_strictly_increasing_byte_wise_like_postgresql_sorts_them()
    {
        var now = new DateTimeOffset(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);
        var ids = Enumerable.Range(0, 10_000).Select(_ => MonotonicUuid.NextV7(now)).ToList();

        for (var i = 1; i < ids.Count; i++)
        {
            Assert.True(ids[i - 1].ToByteArray(bigEndian: true).AsSpan().SequenceCompareTo(ids[i].ToByteArray(bigEndian: true)) < 0);
        }

        Assert.All(ids, id => Assert.Equal(7, id.Version));
        Assert.All(ids, id => Assert.Equal(0b10, id.Variant >> 2));
    }
}
