using Microsoft.EntityFrameworkCore;
using RelayGrid.Messaging.Inbox;
using RelayGrid.Messaging.Outbox;
using RelayGrid.WebhookService.Domain;

namespace RelayGrid.WebhookService.Infrastructure;

/// <summary>
/// Owns schema <c>webhooks</c> (ADR-0003). Every tenant-owned entity has a global query filter bound to
/// the request's tenant, so a query can never return another tenant's rows by accident.
/// </summary>
public sealed class WebhooksDbContext(DbContextOptions<WebhooksDbContext> options, ITenantContext tenant) : DbContext(options)
{
    public const string Schema = "webhooks";

    /// <summary>Named filters (EF Core 10): code may bypass soft-delete with IgnoreQueryFilters([SoftDeleteFilter])
    /// without also dropping tenant isolation. A bare IgnoreQueryFilters() drops ALL filters for the whole query.</summary>
    public const string TenantFilter = "Tenant";

    public const string SoftDeleteFilter = "SoftDelete";

    public DbSet<WebhookEndpoint> Endpoints => Set<WebhookEndpoint>();

    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    public DbSet<WebhookEvent> Events => Set<WebhookEvent>();

    public DbSet<Delivery> Deliveries => Set<Delivery>();

    public DbSet<DeliveryAttempt> DeliveryAttempts => Set<DeliveryAttempt>();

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
            e.HasQueryFilter(TenantFilter, x => x.TenantId == CurrentTenantId);
            e.HasQueryFilter(SoftDeleteFilter, x => x.DeletedAt == null);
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
            s.HasQueryFilter(TenantFilter, x => x.TenantId == CurrentTenantId);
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
            e.HasQueryFilter(TenantFilter, x => x.TenantId == CurrentTenantId);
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
            d.HasQueryFilter(TenantFilter, x => x.TenantId == CurrentTenantId);
        });

        modelBuilder.Entity<DeliveryAttempt>(a =>
        {
            a.ToTable("delivery_attempts");
            a.HasKey(x => x.Id);
            a.Property(x => x.Id).ValueGeneratedNever();
            a.Property(x => x.Outcome).HasMaxLength(32);
            a.Property(x => x.ErrorKind).HasMaxLength(64);
            a.Property(x => x.ErrorMessage).HasMaxLength(DeliveryAttempt.MaxErrorLength);
            a.Property(x => x.ResponseSnippet).HasMaxLength(DeliveryAttempt.MaxSnippetLength);
            a.Property(x => x.TraceId).HasMaxLength(64);
            a.HasOne<Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Cascade);
            a.HasIndex(x => new { x.DeliveryId, x.ReplayGeneration, x.AttemptNumber });
            a.HasIndex(x => new { x.TenantId, x.FinishedAt });
            a.HasQueryFilter(TenantFilter, x => x.TenantId == CurrentTenantId);
        });

        modelBuilder.AddOutbox();
        modelBuilder.AddInbox();
    }
}
