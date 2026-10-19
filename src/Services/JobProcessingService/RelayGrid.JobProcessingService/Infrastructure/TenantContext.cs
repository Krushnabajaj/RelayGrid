namespace RelayGrid.JobProcessingService.Infrastructure;

/// <summary>The tenant of the current request. Set only from authenticated identity, never from the request body.</summary>
public interface ITenantContext
{
    Guid TenantId { get; }
}

public sealed class TenantContext : ITenantContext
{
    public Guid TenantId { get; private set; }

    public bool IsResolved => TenantId != Guid.Empty;

    public void Set(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("Tenant id must not be empty.", nameof(tenantId));
        }

        if (IsResolved && TenantId != tenantId)
        {
            throw new InvalidOperationException("The tenant for this request is already set.");
        }

        TenantId = tenantId;
    }
}
