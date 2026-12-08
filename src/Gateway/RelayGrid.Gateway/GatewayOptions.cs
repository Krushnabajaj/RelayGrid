namespace RelayGrid.Gateway;

/// <summary>Configuration section <c>Gateway</c>.</summary>
public sealed class GatewayOptions
{
    public const string Section = "Gateway";

    /// <summary>
    /// DEVELOPMENT-ONLY TRANSITION (SECURITY.md §11): also forward <c>X-RelayGrid-Dev-Tenant</c>, set from the
    /// authenticated tenant, so services that don't verify the identity token yet keep working through the Gateway.
    /// Start-up refuses to enable it outside Development.
    /// </summary>
    public bool ForwardDevTenantHeader { get; set; }

    /// <summary>Extra per-API-key bucket for write requests (non-GET), on top of the tenant bucket.</summary>
    public double KeyWriteRatePerSec { get; set; } = 20;

    public int KeyWriteBurst { get; set; } = 40;

    /// <summary>Sandboxes one client address may create per hour (ADR-0009).</summary>
    public int SandboxCreationsPerHour { get; set; } = 5;

    /// <summary>
    /// Folder with the built dashboard (<c>src/Web/dist</c>). When set and present, the Gateway serves it on the same
    /// origin as the API, so the browser needs no CORS and holds only an API key. Relative paths are from the content root.
    /// </summary>
    public string? WebRoot { get; set; }
}
