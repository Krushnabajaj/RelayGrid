using Microsoft.EntityFrameworkCore;
using RelayGrid.WebhookService.Domain;

namespace RelayGrid.WebhookService.Infrastructure;

/// <summary>
/// Owns schema <c>webhooks</c> (ADR-0003). Every tenant-owned entity has a global query filter bound to
/// the request's tenant, so a query can never return another tenant's rows by accident.
/// </summary>
public sealed class WebhooksDbContext(DbContextOptions<WebhooksDbContext> options, ITenantContext tenant) : DbContext(options)
{
    public const string Schema = "webhooks";

    public DbSet<WebhookEndpoint> Endpoints => Set<WebhookEndpoint>();

    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    // Referenced by the query filters; EF Core re-evaluates it per context instance.
    private Guid CurrentTenantId => tenant.TenantId;

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", Schema))
            .UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<WebhookEndpoint>(e =>
        {
            e.ToTable("endpoints");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Url).HasMaxLength(EndpointUrlPolicy.MaxLength);
            e.Property(x => x.Description).HasMaxLength(WebhookEndpoint.MaxDescriptionLength);
            e.Property(x => x.RetryPolicy)
                .HasConversion(v => RetryPolicies.ToName(v), v => RetryPolicies.Parse(v))
                .HasMaxLength(32);
            e.HasIndex(x => new { x.TenantId, x.CreatedAt, x.Id });
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId && x.DeletedAt == null);
            e.HasMany<Subscription>().WithOne().HasForeignKey(s => s.EndpointId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Subscription>(s =>
        {
            s.ToTable("subscriptions");
            s.HasKey(x => x.Id);
            s.Property(x => x.Id).ValueGeneratedNever();
            s.Property(x => x.EventType).HasMaxLength(EventTypeName.MaxLength);
            s.HasIndex(x => new { x.EndpointId, x.EventType }).IsUnique();
            s.HasIndex(x => new { x.TenantId, x.EventType });
            s.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });
    }
}
