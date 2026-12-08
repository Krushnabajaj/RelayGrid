using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace RelayGrid.Gateway.Api;

/// <summary>
/// Describes API-key authentication in the Gateway's OpenAPI document. The document covers the routes the Gateway
/// serves itself; proxied routes are documented by each service.
/// </summary>
internal sealed class GatewayOpenApi : IOpenApiDocumentTransformer
{
    public const string SchemeName = "ApiKey";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info.Title = "RelayGrid Gateway";
        document.Info.Description =
            "Gateway-owned routes: sandbox bootstrap, API keys, policy and audit log. Start with POST /v1/sandbox (no key needed), " +
            "then paste the returned apiKey into the X-Api-Key field. Webhook, Simulator and Job routes are forwarded to their services " +
            "with the same key and are documented there.";

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = "X-Api-Key",
            Description = "RelayGrid API key (rg_…). 'Authorization: Bearer rg_…' works too.",
        };
        document.Security ??= [];
        document.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SchemeName, document)] = [] });
        return Task.CompletedTask;
    }
}
