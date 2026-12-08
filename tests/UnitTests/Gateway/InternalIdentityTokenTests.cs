using System.Text;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RelayGrid.Security.Identity;

namespace RelayGrid.UnitTests.Gateway;

public sealed class InternalIdentityTokenTests
{
    private static readonly (string Private, string Public) Keys = IdentityKeys.Generate();
    private static readonly Guid Tenant = Guid.Parse("0199f6a0-0000-7000-8000-000000000001");

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 10, 20, 12, 0, 0, TimeSpan.Zero));

    private static InternalIdentity Identity => new(Tenant, "key_0199f6a0000070008000000000000001", ["events:write", "events:read"], InternalIdentity.SandboxTenant);

    private InternalIdentityIssuer Issuer(string? privatePem = null) =>
        new(IdentityKeys.LoadPrivate(privatePem ?? Keys.Private), new InternalIdentityOptions(), _clock);

    private InternalIdentityVerifier Verifier(string audience = "webhook-service", string? publicPem = null) =>
        new(IdentityKeys.LoadPublic(publicPem ?? Keys.Public), new InternalIdentityOptions { Audience = audience }, _clock);

    [Fact]
    public async Task Issued_token_verifies_and_carries_tenant_principal_and_scopes()
    {
        var token = Issuer().Issue(Identity, "webhook-service");

        var result = await Verifier().VerifyAsync(token);

        Assert.True(result.IsValid, result.Error);
        Assert.Equal(Identity.TenantId, result.Identity!.TenantId);
        Assert.Equal(Identity.Principal, result.Identity.Principal);
        Assert.Equal(Identity.Scopes, result.Identity.Scopes);
        Assert.True(result.Identity.IsSandbox);
        Assert.True(result.Identity.HasScope("events:write"));
    }

    [Fact]
    public void Token_header_and_lifetime_are_as_documented()
    {
        var jwt = new JsonWebToken(Issuer().Issue(Identity, "webhook-service"));

        Assert.Equal("ES256", jwt.Alg);
        Assert.False(string.IsNullOrEmpty(jwt.Kid));
        Assert.Equal("relaygrid-gateway", jwt.Issuer);
        Assert.Equal(["webhook-service"], jwt.Audiences);
        Assert.Equal(TimeSpan.FromSeconds(60), jwt.ValidTo - jwt.ValidFrom);
        Assert.Equal("events:write events:read", jwt.GetClaim("scope").Value);
    }

    [Fact]
    public async Task Valid_until_expiry_plus_skew_then_rejected()
    {
        var token = Issuer().Issue(Identity, "webhook-service");
        var verifier = Verifier();

        _clock.Advance(TimeSpan.FromSeconds(64));
        Assert.True((await verifier.VerifyAsync(token)).IsValid);

        _clock.Advance(TimeSpan.FromSeconds(1)); // 65 s = 60 s lifetime + 5 s skew
        var result = await verifier.VerifyAsync(token);
        Assert.False(result.IsValid);
        Assert.Equal("expired_or_not_yet_valid", result.Error);
    }

    [Fact]
    public async Task Token_from_the_future_is_rejected()
    {
        // Issued by a Gateway whose clock is 30 s ahead of the service's.
        var ahead = new FakeTimeProvider(_clock.GetUtcNow() + TimeSpan.FromSeconds(30));
        var token = new InternalIdentityIssuer(IdentityKeys.LoadPrivate(Keys.Private), new InternalIdentityOptions(), ahead).Issue(Identity, "webhook-service");

        Assert.Equal("expired_or_not_yet_valid", (await Verifier().VerifyAsync(token)).Error);
    }

    [Fact]
    public async Task Wrong_audience_is_rejected()
    {
        var token = Issuer().Issue(Identity, "simulator");

        Assert.Equal("wrong_audience", (await Verifier("webhook-service").VerifyAsync(token)).Error);
    }

    [Fact]
    public async Task Tampered_payload_is_rejected()
    {
        var parts = Issuer().Issue(Identity, "webhook-service").Split('.');
        var payload = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[1]))
            .Replace(Tenant.ToString(), Guid.CreateVersion7().ToString(), StringComparison.Ordinal);
        var forged = $"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}";

        Assert.Equal("bad_signature", (await Verifier().VerifyAsync(forged)).Error);
    }

    [Fact]
    public async Task Tampered_signature_is_rejected()
    {
        var parts = Issuer().Issue(Identity, "webhook-service").Split('.');
        var signature = Base64UrlEncoder.DecodeBytes(parts[2]);
        signature[0] ^= 0xFF;
        var forged = $"{parts[0]}.{parts[1]}.{Base64UrlEncoder.Encode(signature)}";

        Assert.False((await Verifier().VerifyAsync(forged)).IsValid);
    }

    [Fact]
    public async Task Token_signed_by_another_key_is_rejected()
    {
        var other = IdentityKeys.Generate();
        var token = Issuer(other.PrivatePem).Issue(Identity, "webhook-service");

        Assert.Equal("bad_signature", (await Verifier().VerifyAsync(token)).Error);
    }

    [Fact]
    public async Task Unsigned_and_symmetric_tokens_are_rejected()
    {
        var verifier = Verifier();
        var claims = new Dictionary<string, object> { ["sub"] = "key_x", ["tenant_id"] = Tenant.ToString() };
        var now = _clock.GetUtcNow().UtcDateTime;
        var descriptor = new SecurityTokenDescriptor { Issuer = "relaygrid-gateway", Audience = "webhook-service", Claims = claims, IssuedAt = now, NotBefore = now, Expires = now.AddMinutes(1) };

        var unsigned = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
        Assert.False((await verifier.VerifyAsync(unsigned)).IsValid);

        // Algorithm confusion: HMAC "signed" with the public key text must not pass as ES256.
        descriptor.SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Keys.Public)), SecurityAlgorithms.HmacSha256);
        var hmac = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
        Assert.False((await verifier.VerifyAsync(hmac)).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-jwt")]
    [InlineData("a.b.c")]
    public async Task Missing_or_garbage_tokens_are_rejected(string? token)
    {
        Assert.False((await Verifier().VerifyAsync(token)).IsValid);
    }

    [Fact]
    public void Keys_load_from_base64_pem_and_the_issuer_requires_the_private_key()
    {
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(Keys.Private));

        Assert.Equal(IdentityKeys.LoadPrivate(Keys.Private).KeyId, IdentityKeys.LoadPrivate(base64).KeyId);
        Assert.Equal(IdentityKeys.LoadPrivate(Keys.Private).KeyId, IdentityKeys.LoadPublic(Keys.Public).KeyId);
        Assert.Throws<InvalidOperationException>(() => new InternalIdentityIssuer(IdentityKeys.LoadPublic(Keys.Public), new InternalIdentityOptions(), _clock));
        Assert.Throws<InvalidOperationException>(() => IdentityKeys.LoadPrivate(""));
        Assert.Throws<InvalidOperationException>(() => IdentityKeys.LoadPrivate("bm90IGEga2V5"));
    }
}
