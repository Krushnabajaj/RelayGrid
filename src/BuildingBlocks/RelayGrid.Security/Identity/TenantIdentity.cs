using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace RelayGrid.Security.Identity;

/// <summary>
/// How a downstream service learns the calling tenant on its public <c>/v1</c> routes.
/// <list type="number">
/// <item>An <c>X-RelayGrid-Identity</c> token from the Gateway. If the header is present it must verify (ES256,
/// issuer, this service's audience, lifetime); an invalid token is a 401 even if a development header is also sent.</item>
/// <item>Only when <c>DevAuth:Enabled</c> is true (start-up refuses that in Production): the development header
/// <c>X-RelayGrid-Dev-Tenant</c>, so tests, the API explorer and local tools can call a service directly.</item>
/// </list>
/// Anything else is a 401 Problem Details.
/// </summary>
public static class TenantIdentity
{
    public const string DevTenantHeader = "X-RelayGrid-Dev-Tenant";

    public const string DevAuthSetting = "DevAuth:Enabled";

    /// <summary>The tenant for this request, or a ready-made 401 result.</summary>
    public static async Task<(Guid TenantId, IResult? Problem)> ResolveAsync(HttpContext http)
    {
        if (http.Request.Headers.ContainsKey(InternalIdentityDefaults.HeaderName))
        {
            IdentityVerification result;
            try
            {
                result = await http.VerifyInternalIdentityAsync();
            }
            catch (InvalidOperationException e)
            {
                // No public key configured (only possible in Development, where start-up allows it).
                result = IdentityVerification.Failed("verifier_not_configured: " + e.Message);
            }

            if (result.Identity is { } identity && identity.TenantId != Guid.Empty)
            {
                return (identity.TenantId, null);
            }

            http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("RelayGrid.Security.TenantIdentity")
                .LogWarning("Rejected internal identity token on {Method} {Path}: {Reason}", http.Request.Method, http.Request.Path, result.Error ?? "no tenant");
            return (Guid.Empty, Unauthorized("Authentication required", "The identity token was not accepted. Call this API through the RelayGrid Gateway."));
        }

        if (http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>(DevAuthSetting))
        {
            return Guid.TryParse(http.Request.Headers[DevTenantHeader], out var tenantId) && tenantId != Guid.Empty
                ? (tenantId, null)
                : (Guid.Empty, Unauthorized("Tenant required", $"Call through the Gateway with an API key, or (development only) send a tenant UUID in the {DevTenantHeader} header."));
        }

        return (Guid.Empty, Unauthorized("Authentication required", "This service only accepts requests forwarded by the RelayGrid Gateway."));
    }

    /// <summary>
    /// Fails start-up when the service could never verify a token: outside development shortcuts, a missing or invalid
    /// public key is a configuration error, not something to discover on the first request.
    /// </summary>
    public static void EnsureVerifierConfigured(IServiceProvider services, IConfiguration configuration)
    {
        try
        {
            services.GetRequiredService<InternalIdentityVerifier>();
        }
        catch (InvalidOperationException e) when (configuration.GetValue<bool>(DevAuthSetting))
        {
            services.GetService<ILoggerFactory>()?.CreateLogger("RelayGrid.Security.TenantIdentity")
                .LogWarning("Gateway identity tokens can't be verified ({Reason}); only the development tenant header works. Run scripts/setup/init-env.sh --add-missing.", e.Message);
        }
        catch (InvalidOperationException e)
        {
            throw new InvalidOperationException(
                $"{e.Message} Set {InternalIdentityDefaults.PublicKeyVariable} (scripts/setup/init-env.sh writes it to .env) or InternalIdentity:PublicKey.", e);
        }
    }

    private static IResult Unauthorized(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, title: title, detail: detail);
}
