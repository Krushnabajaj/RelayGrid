using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace RelayGrid.FailureSimulator.Api;

/// <summary>
/// Describes the development-only tenant header in the OpenAPI document, so the local API explorer shows a field
/// for it. The Gateway path (API key → identity token) is what clients use; this header works only with DevAuth:Enabled.
/// </summary>
internal sealed class DevTenantOpenApi : IOpenApiDocumentTransformer
{
    public const string SchemeName = "DevTenant";

    /// <summary>A fixed tenant id pre-filled in the local explorer. Any UUID works; each one is a separate tenant.</summary>
    public const string ExampleTenantId = "0199f6a0-0000-7000-8000-000000000001";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info.Description =
            "Local development API. Every /v1 call needs the X-RelayGrid-Dev-Tenant header (any UUID; each UUID is an isolated tenant). " +
            "This header is a development-only shortcut; through the Gateway, the API key identifies the tenant. " +
            "POST /hooks/{scenarioId} is the receiver the Job Service calls; it ignores the tenant header.";

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = TenantFilter.HeaderName,
            Description = "Development-only tenant id (UUID).",
        };
        document.Security ??= [];
        document.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SchemeName, document)] = [] });
        return Task.CompletedTask;
    }
}
