using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RelayGrid.Contracts;
using RelayGrid.Outbound;
using RelayGrid.WebhookService.Domain;
using RelayGrid.WebhookService.Infrastructure;

namespace RelayGrid.WebhookService.Api;

/// <summary>
/// Service-to-service API for the Job Service (never routed by the Gateway). Callers prove themselves with a shared
/// internal token (<c>Internal:Token</c> / <c>RG_INTERNAL_TOKEN</c>), compared in constant time. The Gateway's signed
/// identity tokens will replace this shared secret when the services adopt them.
/// </summary>
internal static class InternalApi
{
    public const string TokenConfigKey = "Internal:Token";
    public const string TokenEnvironmentKey = "RG_INTERNAL_TOKEN";

    public static IEndpointRouteBuilder MapInternalApi(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/internal/v1").ExcludeFromDescription().AddEndpointFilter(RequireInternalToken);
        group.MapGet("/deliveries/{deliveryId:guid}/dispatch", GetDispatchSpec);
        return app;
    }

    private static async ValueTask<object?> RequireInternalToken(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var configuration = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var expected = configuration[TokenConfigKey] ?? configuration[TokenEnvironmentKey];
        var supplied = context.HttpContext.Request.Headers[DeliveryDispatchSpecV1.InternalTokenHeader].ToString();
        if (string.IsNullOrEmpty(expected) || expected.Length < 16
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(supplied)))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Internal endpoint", detail: "A valid internal service token is required.");
        }

        return await next(context);
    }

    /// <summary>Everything needed for one attempt, read fresh. 409 tells the worker to stop: the delivery is finished or replayed.</summary>
    private static async Task<IResult> GetDispatchSpec(
        Guid deliveryId, int generation, WebhooksDbContext db, SecretProtector protector, TimeProvider clock, CancellationToken ct)
    {
        // Internal callers have no tenant context; tenant ownership is carried by the delivery row itself.
        var delivery = await db.Deliveries.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(d => d.Id == deliveryId, ct);
        if (delivery is null)
        {
            return TypedResults.NotFound();
        }

        if (generation != delivery.ReplayGeneration)
        {
            return TypedResults.Conflict(new DispatchRefusedV1("stale_generation", DeliveryStates.ToName(delivery.State)));
        }

        if (DeliveryStates.IsTerminal(delivery.State))
        {
            return TypedResults.Conflict(new DispatchRefusedV1("delivery_finished", DeliveryStates.ToName(delivery.State)));
        }

        var evt = await db.Events.IgnoreQueryFilters().AsNoTracking().SingleAsync(e => e.Id == delivery.EventId, ct);
        var endpoint = await db.Endpoints.IgnoreQueryFilters().SingleAsync(e => e.Id == delivery.EndpointId, ct);
        if (endpoint.SigningSecretEncrypted is null)
        {
            // Endpoints created before signing existed get a secret on first use (rotate to see it).
            endpoint.SetSigningSecret(protector.Protect(StandardWebhooks.GenerateSecret(), endpoint.Id));
            await db.SaveChangesAsync(ct);
        }

        var secrets = new List<string> { protector.Unprotect(endpoint.SigningSecretEncrypted!, endpoint.Id) };
        if (endpoint.PreviousSigningSecretEncrypted is { } previous && endpoint.PreviousSecretExpiresAt > clock.GetUtcNow())
        {
            secrets.Add(protector.Unprotect(previous, endpoint.Id));
        }

        return TypedResults.Ok(new DeliveryDispatchSpecV1(
            delivery.Id,
            delivery.TenantId,
            delivery.ReplayGeneration,
            evt.Id,
            evt.EventType,
            evt.OccurredAt,
            evt.Payload,
            endpoint.Id,
            endpoint.Url,
            EndpointActive: endpoint.Enabled && endpoint.DeletedAt is null,
            endpoint.TimeoutMs,
            secrets));
    }
}
