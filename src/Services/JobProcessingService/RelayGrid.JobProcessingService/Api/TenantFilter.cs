using RelayGrid.Security.Identity;
using RelayGrid.JobProcessingService.Infrastructure;

namespace RelayGrid.JobProcessingService.Api;

/// <summary>
/// Resolves the tenant for every <c>/v1</c> route: the Gateway's signed identity token, or the development-only
/// <c>X-RelayGrid-Dev-Tenant</c> header when <c>DevAuth:Enabled</c> (refused in Production). See <see cref="TenantIdentity"/>.
/// </summary>
internal static class TenantFilter
{
    public const string HeaderName = TenantIdentity.DevTenantHeader;

    public static async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var (tenantId, problem) = await TenantIdentity.ResolveAsync(http);
        if (problem is not null)
        {
            return problem;
        }

        http.RequestServices.GetRequiredService<TenantContext>().Set(tenantId);
        return await next(context);
    }
}
