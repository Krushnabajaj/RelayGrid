using RelayGrid.Security.Identity;

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>
/// Stands in for the Gateway: one ES256 key pair for the whole test run. Services under test get the public key
/// (<c>InternalIdentity:PublicKey</c>) and clients send tokens signed with the private key, exactly as forwarded
/// requests do, so tests exercise the production path rather than the development header.
/// </summary>
public static class TestIdentity
{
    private static readonly (string PrivatePem, string PublicPem) Keys = IdentityKeys.Generate();

    public static readonly string[] AllScopes = ["endpoints:manage", "events:write", "events:read", "deliveries:replay", "keys:manage", "policies:read"];

    public static string PublicKey => Keys.PublicPem;

    public static string Issue(Guid tenantId, string audience, TimeProvider? clock = null, IReadOnlyList<string>? scopes = null) =>
        new InternalIdentityIssuer(IdentityKeys.LoadPrivate(Keys.PrivatePem), new InternalIdentityOptions(), clock ?? TimeProvider.System)
            .Issue(new InternalIdentity(tenantId, "key_test", scopes ?? AllScopes), audience);

    /// <summary>Adds a freshly minted token to every request (tokens live 60 s; some tests run longer).</summary>
    public sealed class Handler(Guid tenantId, string audience) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Remove(InternalIdentityDefaults.HeaderName);
            request.Headers.Add(InternalIdentityDefaults.HeaderName, Issue(tenantId, audience));
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>A clock fixed at one instant, for issuing tokens that are already expired or not yet valid.</summary>
    public sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
