using System.Text;
using RelayGrid.Outbound;

namespace RelayGrid.UnitTests.Outbound;

public sealed class StandardWebhooksTests
{
    // Test vector published with the Standard Webhooks / Svix reference libraries.
    private const string VectorSecret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";
    private const string VectorId = "msg_p5jXN8AQM9LWM0D4loKWxJek";
    private const long VectorTimestamp = 1614265330;
    private static readonly byte[] VectorBody = Encoding.UTF8.GetBytes("{\"test\": 2432232314}");
    private const string VectorSignature = "v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=";

    private static readonly DateTimeOffset VectorTime = DateTimeOffset.FromUnixTimeSeconds(VectorTimestamp);

    [Fact]
    public void Matches_the_published_test_vector() =>
        Assert.Equal(VectorSignature, StandardWebhooks.Sign(VectorSecret, VectorId, VectorTimestamp, VectorBody));

    [Fact]
    public void Verifies_a_valid_signature_and_accepts_any_matching_entry()
    {
        Assert.True(StandardWebhooks.Verify(VectorSecret, VectorId, "1614265330", VectorSignature, VectorBody, VectorTime));
        Assert.True(StandardWebhooks.Verify(VectorSecret, VectorId, "1614265330", "v1,bm90LWl0 " + VectorSignature, VectorBody, VectorTime));
    }

    [Fact]
    public void Rejects_tampered_body_wrong_id_wrong_secret_and_stale_timestamps()
    {
        Assert.False(StandardWebhooks.Verify(VectorSecret, VectorId, "1614265330", VectorSignature, Encoding.UTF8.GetBytes("{\"test\": 2432232315}"), VectorTime));
        Assert.False(StandardWebhooks.Verify(VectorSecret, "msg_other", "1614265330", VectorSignature, VectorBody, VectorTime));
        Assert.False(StandardWebhooks.Verify(StandardWebhooks.GenerateSecret(), VectorId, "1614265330", VectorSignature, VectorBody, VectorTime));
        Assert.False(StandardWebhooks.Verify(VectorSecret, VectorId, "1614265330", VectorSignature, VectorBody, VectorTime.AddMinutes(6)));
        Assert.False(StandardWebhooks.Verify(VectorSecret, VectorId, "not-a-number", VectorSignature, VectorBody, VectorTime));
    }

    [Fact]
    public void Rotation_header_carries_one_signature_per_secret_each_verifiable()
    {
        var current = StandardWebhooks.GenerateSecret();
        var previous = StandardWebhooks.GenerateSecret();
        var header = StandardWebhooks.SignatureHeaderValue([current, previous], "dlv_1", 1_800_000_000, "{}"u8);
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

        Assert.Equal(2, header.Split(' ').Length);
        Assert.True(StandardWebhooks.Verify(current, "dlv_1", "1800000000", header, "{}"u8, now));
        Assert.True(StandardWebhooks.Verify(previous, "dlv_1", "1800000000", header, "{}"u8, now));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("secret", false)]
    [InlineData("whsec_", false)]
    [InlineData("whsec_not base64!", false)]
    [InlineData(VectorSecret, true)]
    public void Validates_secret_format(string? secret, bool valid) => Assert.Equal(valid, StandardWebhooks.IsValidSecret(secret));

    [Fact]
    public void Generated_secrets_are_valid_and_unique()
    {
        var a = StandardWebhooks.GenerateSecret();
        Assert.True(StandardWebhooks.IsValidSecret(a));
        Assert.NotEqual(a, StandardWebhooks.GenerateSecret());
    }
}
