namespace RelayGrid.Policy.Domain;

public enum TenantKind
{
    Standard,
    Sandbox,
}

public sealed class Tenant
{
    public const int MaxNameLength = 100;

    private Tenant()
    {
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public TenantKind Kind { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Sandbox tenants only: after this instant the tenant's keys stop working and the cleanup job purges it.</summary>
    public DateTimeOffset? ExpiresAt { get; private set; }

    public DateTimeOffset? DisabledAt { get; private set; }

    public static Tenant CreateStandard(string name, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), Name = name, Kind = TenantKind.Standard, CreatedAt = now };

    public static Tenant CreateSandbox(DateTimeOffset now, TimeSpan lifetime)
    {
        var id = Guid.CreateVersion7();
        return new() { Id = id, Name = $"sandbox-{id.ToString("N")[^8..]}", Kind = TenantKind.Sandbox, CreatedAt = now, ExpiresAt = now + lifetime };
    }

    public bool IsUsable(DateTimeOffset now) => DisabledAt is null && (ExpiresAt is not { } expires || now < expires);
}
