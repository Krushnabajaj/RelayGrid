namespace RelayGrid.Policy.Domain;

/// <summary>
/// Reserved for the browser session token of ADR-0009 (dashboard "Try the demo"). The table exists so the schema is
/// complete; M2 hands the sandbox's first API key to the caller instead, and no rows are written yet.
/// </summary>
public sealed class SandboxSession
{
    private SandboxSession()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public byte[] TokenHash { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }
}
