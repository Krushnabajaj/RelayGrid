using RelayGrid.JobProcessingService.Infrastructure;

namespace RelayGrid.JobProcessingService.Api;

/// <summary>
/// DEVELOPMENT-ONLY SHORTCUT (listed in SECURITY.md §11): until the Gateway exists (M2), the tenant comes from
/// the <c>X-RelayGrid-Dev-Tenant</c> header. Startup refuses to enable this in Production, and M2 replaces it
/// with the Gateway's signed internal identity token.
/// </summary>
internal static class DevTenantFilter
{
    public const string HeaderName = "X-RelayGrid-Dev-Tenant";

    public static async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var enabled = http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("DevAuth:Enabled");
        if (!enabled)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Authentication required",
                detail: "This service only accepts requests through the RelayGrid Gateway.");
        }

        if (!Guid.TryParse(http.Request.Headers[HeaderName], out var tenantId) || tenantId == Guid.Empty)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Tenant required",
                detail: $"Send the development tenant id as a UUID in the {HeaderName} header.");
        }

        http.RequestServices.GetRequiredService<TenantContext>().Set(tenantId);
        return await next(context);
    }
}
