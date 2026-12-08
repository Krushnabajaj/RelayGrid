using Microsoft.EntityFrameworkCore;
using RelayGrid.Policy.Domain;

namespace RelayGrid.Policy.Infrastructure;

/// <summary>
/// Owns schema <c>policy</c> (ADR-0003), reached as role rg_policy. Unlike the Webhook Service there are no global
/// tenant filters: authenticating a key is inherently a cross-tenant lookup. Every tenant-scoped query in
/// <see cref="Services"/> filters by tenant explicitly.
/// </summary>
public sealed class PolicyDbContext(DbContextOptions<PolicyDbContext> options) : DbContext(options)
{
    public const string Schema = "policy";

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    public DbSet<TenantPolicy> TenantPolicies => Set<TenantPolicy>();

    public DbSet<AuditEntry> AuditLog => Set<AuditEntry>();

    public DbSet<SandboxSession> SandboxSessions => Set<SandboxSession>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", Schema))
            .UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Tenant>(t =>
        {
            t.ToTable("tenants", tb => tb.HasCheckConstraint("ck_tenants_sandbox_expires", "kind <> 'sandbox' OR expires_at IS NOT NULL"));
            t.HasKey(x => x.Id);
            t.Property(x => x.Id).ValueGeneratedNever();
            t.Property(x => x.Name).HasMaxLength(Tenant.MaxNameLength);
            t.Property(x => x.Kind).HasConversion(v => v == TenantKind.Sandbox ? "sandbox" : "standard", v => v == "sandbox" ? TenantKind.Sandbox : TenantKind.Standard).HasMaxLength(16);
            // Drives the hourly sandbox purge.
            t.HasIndex(x => x.ExpiresAt).HasFilter("kind = 'sandbox'");
            t.HasMany<ApiKey>().WithOne().HasForeignKey(k => k.TenantId).OnDelete(DeleteBehavior.Cascade);
            t.HasOne<TenantPolicy>().WithOne().HasForeignKey<TenantPolicy>(p => p.TenantId).OnDelete(DeleteBehavior.Cascade);
            t.HasMany<SandboxSession>().WithOne().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApiKey>(k =>
        {
            k.ToTable("api_keys", tb => tb.HasCheckConstraint("ck_api_keys_secret_hash_length", "octet_length(secret_hash) = 32"));
            k.HasKey(x => x.Id);
            k.Property(x => x.Id).ValueGeneratedNever();
            k.Property(x => x.Prefix).HasMaxLength(ApiKeyFormat.PrefixLength).IsFixedLength();
            k.Property(x => x.Name).HasMaxLength(ApiKey.MaxNameLength);
            k.HasIndex(x => x.Prefix).IsUnique();
            k.HasIndex(x => new { x.TenantId, x.CreatedAt });
        });

        modelBuilder.Entity<TenantPolicy>(p =>
        {
            p.ToTable("tenant_policies");
            p.HasKey(x => x.TenantId);
            p.Property(x => x.AllowedDestinations)
                .HasConversion(v => v == AllowedDestinations.SimulatorOnly ? "simulator_only" : "any_public", v => v == "simulator_only" ? AllowedDestinations.SimulatorOnly : AllowedDestinations.AnyPublic)
                .HasMaxLength(32);
        });

        modelBuilder.Entity<AuditEntry>(a =>
        {
            a.ToTable("audit_log");
            a.HasKey(x => x.Id);
            a.Property(x => x.Id).ValueGeneratedNever();
            a.Property(x => x.Actor).HasMaxLength(64);
            a.Property(x => x.Action).HasMaxLength(64);
            a.Property(x => x.TargetType).HasMaxLength(32);
            a.Property(x => x.TargetId).HasMaxLength(64);
            a.Property(x => x.IpHash).HasMaxLength(32);
            a.Property(x => x.Details).HasColumnType("jsonb");
            // Ids are UUIDv7 (time-ordered), so (tenant_id, id) serves "newest first" pages.
            a.HasIndex(x => new { x.TenantId, x.Id });
        });

        modelBuilder.Entity<SandboxSession>(s =>
        {
            s.ToTable("sandbox_sessions");
            s.HasKey(x => x.Id);
            s.Property(x => x.Id).ValueGeneratedNever();
            s.HasIndex(x => x.TokenHash).IsUnique();
        });
    }
}
