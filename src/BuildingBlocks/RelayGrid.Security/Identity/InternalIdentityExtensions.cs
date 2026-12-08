using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace RelayGrid.Security.Identity;

public static class InternalIdentityExtensions
{
    /// <summary>
    /// Gateway: registers <see cref="InternalIdentityIssuer"/>. The private key comes from <c>InternalIdentity:PrivateKey</c>,
    /// falling back to <c>RG_IDENTITY_PRIVATE_KEY</c> (written to .env by scripts/setup/init-env.sh).
    /// </summary>
    public static IServiceCollection AddInternalIdentityIssuer(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<InternalIdentityOptions>()
            .Bind(configuration.GetSection(InternalIdentityOptions.Section))
            .PostConfigure(o =>
            {
                if (string.IsNullOrWhiteSpace(o.PrivateKey) && configuration[InternalIdentityDefaults.PrivateKeyVariable] is { Length: > 0 } key)
                {
                    o.PrivateKey = key;
                }
            });
        services.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<InternalIdentityOptions>>().Value;
            return new InternalIdentityIssuer(IdentityKeys.LoadPrivate(options.PrivateKey), options, sp.GetService<TimeProvider>() ?? TimeProvider.System);
        });
        return services;
    }

    /// <summary>
    /// Downstream service: registers <see cref="InternalIdentityVerifier"/> for <paramref name="audience"/> (for example
    /// <c>webhook-service</c>). The public key comes from <c>InternalIdentity:PublicKey</c>, falling back to <c>RG_IDENTITY_PUBLIC_KEY</c>.
    /// </summary>
    public static IServiceCollection AddInternalIdentityVerifier(this IServiceCollection services, IConfiguration configuration, string audience)
    {
        services.AddOptions<InternalIdentityOptions>()
            .Bind(configuration.GetSection(InternalIdentityOptions.Section))
            .PostConfigure(o =>
            {
                if (string.IsNullOrWhiteSpace(o.PublicKey) && configuration[InternalIdentityDefaults.PublicKeyVariable] is { Length: > 0 } key)
                {
                    o.PublicKey = key;
                }

                if (string.IsNullOrWhiteSpace(o.Audience))
                {
                    o.Audience = audience;
                }
            });
        services.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<InternalIdentityOptions>>().Value;
            return new InternalIdentityVerifier(IdentityKeys.LoadPublic(options.PublicKey), options, sp.GetService<TimeProvider>() ?? TimeProvider.System);
        });
        return services;
    }

    /// <summary>
    /// Adds an endpoint filter that rejects requests without a valid <c>X-RelayGrid-Identity</c> token with 401 Problem
    /// Details, and otherwise makes the identity available through <see cref="GetInternalIdentity"/>. Apply it to a
    /// route group, for example <c>app.MapGroup("/v1").RequireInternalIdentity()</c>.
    /// </summary>
    public static TBuilder RequireInternalIdentity<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(InternalIdentityFilter.InvokeAsync);

    /// <summary>The verified identity of the current request, or null when <see cref="RequireInternalIdentity"/> did not run.</summary>
    public static InternalIdentity? GetInternalIdentity(this HttpContext context) =>
        context.Features.Get<InternalIdentityFeature>()?.Identity;

    /// <summary>Verifies the identity header and stores the result on the request. Usable from custom middleware too.</summary>
    public static async Task<IdentityVerification> VerifyInternalIdentityAsync(this HttpContext context)
    {
        var verifier = context.RequestServices.GetRequiredService<InternalIdentityVerifier>();
        var result = await verifier.VerifyAsync(context.Request.Headers[InternalIdentityDefaults.HeaderName].ToString());
        if (result.Identity is { } identity)
        {
            context.Features.Set(new InternalIdentityFeature(identity));
        }

        return result;
    }
}

/// <summary>Request feature holding the verified identity.</summary>
public sealed record InternalIdentityFeature(InternalIdentity Identity);

internal static class InternalIdentityFilter
{
    public static async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var result = await http.VerifyInternalIdentityAsync();
        if (!result.IsValid)
        {
            http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("RelayGrid.Security.InternalIdentity")
                .LogWarning("Rejected internal identity token on {Method} {Path}: {Reason}", http.Request.Method, http.Request.Path, result.Error);
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Authentication required",
                detail: "This service only accepts requests forwarded by the RelayGrid Gateway.");
        }

        return await next(context);
    }
}
