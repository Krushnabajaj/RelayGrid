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

    public DbSet<WebhookEvent> Events => Set<WebhookEvent>();

    public DbSet<Delivery> Deliveries => Set<Delivery>();

    /// <summary>Internal; not tenant-filtered because it is never exposed through the API.</summary>
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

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

        modelBuilder.Entity<WebhookEvent>(e =>
        {
            e.ToTable("events");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.EventType).HasMaxLength(EventTypeName.MaxLength);
            // json (not jsonb) keeps the payload byte-for-byte as received: key order and spacing survive.
            e.Property(x => x.Payload).HasColumnType("json");
            e.Property(x => x.IdempotencyKey).HasMaxLength(Idempotency.MaxKeyLength);
            e.HasIndex(x => new { x.TenantId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => new { x.TenantId, x.AcceptedAt, x.Id });
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });

        modelBuilder.Entity<Delivery>(d =>
        {
            d.ToTable("deliveries");
            d.HasKey(x => x.Id);
            d.Property(x => x.Id).ValueGeneratedNever();
            d.Property(x => x.State)
                .HasConversion(v => DeliveryStates.ToName(v), v => DeliveryStates.Parse(v))
                .HasMaxLength(32);
            d.Property(x => x.LastError).HasMaxLength(1000);
            d.HasOne<WebhookEvent>().WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
            d.HasOne<WebhookEndpoint>().WithMany().HasForeignKey(x => x.EndpointId).OnDelete(DeleteBehavior.Restrict);
            d.HasIndex(x => x.EventId);
            d.HasIndex(x => new { x.TenantId, x.CreatedAt, x.Id });
            d.HasIndex(x => new { x.TenantId, x.State, x.CreatedAt });
            d.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });

        modelBuilder.Entity<OutboxMessage>(o =>
        {
            o.ToTable("outbox");
            o.HasKey(x => x.Id);
            o.Property(x => x.Id).ValueGeneratedNever();
            o.Property(x => x.MessageType).HasMaxLength(100);
            o.Property(x => x.Payload).HasColumnType("jsonb");
            o.HasIndex(x => x.CreatedAt).HasFilter("published_at IS NULL").HasDatabaseName("ix_outbox_unpublished");
        });
    }
}
