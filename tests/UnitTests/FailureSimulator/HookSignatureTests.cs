using System.Globalization;
using System.Text;
using RelayGrid.FailureSimulator.Security;
using RelayGrid.Outbound;

namespace RelayGrid.UnitTests.FailureSimulator;

/// <summary>
/// The simulator's receiver-side check. The HMAC itself is RelayGrid.Outbound's <see cref="StandardWebhooks"/>
/// (tested in UnitTests/Outbound); these tests cover the reasons the hook endpoint reports and the delegation.
/// </summary>
public sealed class HookSignatureTests
{
    // The test vector published with the Standard Webhooks reference libraries.
    private const string VectorSecret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";
    private const string VectorId = "msg_p5jXN8AQM9LWM0D4loKWxJek";
    private const long VectorTimestamp = 1614265330;
    private const string VectorSignature = "v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=";

    private static readonly byte[] VectorBody = Encoding.UTF8.GetBytes("{\"test\": 2432232314}");
    private static readonly DateTimeOffset VectorTime = DateTimeOffset.FromUnixTimeSeconds(VectorTimestamp);

    [Fact]
    public void The_published_test_vector_is_valid() =>
        Assert.Equal(SignatureCheck.Valid, HookSignature.Check(VectorSecret, VectorId, "1614265330", VectorSignature, VectorBody, VectorTime));

    [Fact]
    public void A_tampered_body_or_another_id_does_not_match()
    {
        var tampered = (byte[])VectorBody.Clone();
        tampered[^2] ^= 0x01;

        Assert.Equal(SignatureCheck.NoMatchingSignature, HookSignature.Check(VectorSecret, VectorId, "1614265330", VectorSignature, tampered, VectorTime));
        Assert.Equal(SignatureCheck.NoMatchingSignature, HookSignature.Check(VectorSecret, "msg_other", "1614265330", VectorSignature, VectorBody, VectorTime));
        Assert.Equal(SignatureCheck.NoMatchingSignature, HookSignature.Check(StandardWebhooks.GenerateSecret(), VectorId, "1614265330", VectorSignature, VectorBody, VectorTime));
    }

    [Theory]
    [InlineData(-301, SignatureCheck.TimestampTooOld)]
    [InlineData(-300, SignatureCheck.Valid)]
    [InlineData(300, SignatureCheck.Valid)]
    [InlineData(301, SignatureCheck.TimestampTooNew)]
    [InlineData(-86_400, SignatureCheck.TimestampTooOld)]
    public void Timestamps_more_than_five_minutes_off_are_rejected_even_when_correctly_signed(int offsetSeconds, SignatureCheck expected)
    {
        var sentAt = VectorTimestamp + offsetSeconds;
        var signature = StandardWebhooks.Sign(VectorSecret, VectorId, sentAt, VectorBody);

        var check = HookSignature.Check(VectorSecret, VectorId, sentAt.ToString(CultureInfo.InvariantCulture), signature, VectorBody, VectorTime);

        Assert.Equal(expected, check);
    }

    [Fact]
    public void One_valid_signature_among_several_is_enough_and_other_versions_are_ignored()
    {
        var rotatedOut = StandardWebhooks.Sign(StandardWebhooks.GenerateSecret(), VectorId, VectorTimestamp, VectorBody);

        Assert.Equal(SignatureCheck.Valid, HookSignature.Check(VectorSecret, VectorId, "1614265330", $"{rotatedOut} {VectorSignature}", VectorBody, VectorTime));
        Assert.Equal(SignatureCheck.NoMatchingSignature,
            HookSignature.Check(VectorSecret, VectorId, "1614265330", "v1a," + VectorSignature["v1,".Length..], VectorBody, VectorTime));
    }

    [Theory]
    [InlineData(null, "1614265330", VectorSignature)]
    [InlineData("", "1614265330", VectorSignature)]
    [InlineData(VectorId, null, VectorSignature)]
    [InlineData(VectorId, "1614265330", null)]
    [InlineData(VectorId, "1614265330", "   ")]
    public void Missing_headers_are_reported(string? id, string? timestamp, string? signature) =>
        Assert.Equal(SignatureCheck.MissingHeaders, HookSignature.Check(VectorSecret, id, timestamp, signature, VectorBody, VectorTime));

    [Theory]
    [InlineData("soon")]
    [InlineData("-1614265330")]
    [InlineData("1614265330.5")]
    [InlineData(" 1614265330")]
    [InlineData("99999999999999999999")]
    public void Timestamps_must_be_unix_seconds(string timestamp) =>
        Assert.Equal(SignatureCheck.InvalidTimestamp, HookSignature.Check(VectorSecret, VectorId, timestamp, VectorSignature, VectorBody, VectorTime));

    [Theory]
    [InlineData("v1,")]
    [InlineData("v1,not base64!!")]
    [InlineData(",g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=")]
    public void Malformed_signature_entries_never_verify(string header) =>
        Assert.Equal(SignatureCheck.NoMatchingSignature, HookSignature.Check(VectorSecret, VectorId, "1614265330", header, VectorBody, VectorTime));
}
