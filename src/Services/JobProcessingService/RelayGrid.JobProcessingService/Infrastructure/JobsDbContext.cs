using Microsoft.EntityFrameworkCore;
using RelayGrid.JobProcessingService.Domain;
using RelayGrid.Messaging.Inbox;
using RelayGrid.Messaging.Outbox;

namespace RelayGrid.JobProcessingService.Infrastructure;

/// <summary>
/// Owns schema <c>jobs</c> (ADR-0003). The tenant filter protects the public jobs API; the dispatcher works across
/// tenants with set-based SQL and bypasses it deliberately (it never serves a request).
/// </summary>
public sealed class JobsDbContext(DbContextOptions<JobsDbContext> options, ITenantContext tenant) : DbContext(options)
{
    public const string Schema = "jobs";
    public const string TenantFilter = "Tenant";

    public DbSet<Job> Jobs => Set<Job>();

    public DbSet<JobExecution> Executions => Set<JobExecution>();

    public DbSet<WorkerRecord> Workers => Set<WorkerRecord>();

    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    private Guid CurrentTenantId => tenant.TenantId;

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", Schema))
            .UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Job>(j =>
        {
            j.ToTable("jobs");
            j.HasKey(x => x.Id);
            j.Property(x => x.Id).ValueGeneratedNever();
            j.Property(x => x.JobType).HasMaxLength(64);
            j.Property(x => x.DedupKey).HasMaxLength(128);
            j.Property(x => x.RetryPolicy).HasMaxLength(32);
            j.Property(x => x.State).HasConversion(v => JobStates.ToName(v), v => JobStates.Parse(v)).HasMaxLength(32);
            j.Property(x => x.LeaseOwner).HasMaxLength(128);
            j.Property(x => x.LastError).HasMaxLength(1000);
            j.Property(x => x.TraceParent).HasMaxLength(64);
            j.HasIndex(x => x.DedupKey).IsUnique();
            j.HasIndex(x => x.RunAt).HasFilter("state = 'queued'").HasDatabaseName("ix_jobs_due");                     // claiming
            j.HasIndex(x => x.LeaseExpiresAt).HasFilter("state = 'running'").HasDatabaseName("ix_jobs_leases");     // recovery
            j.HasIndex(x => x.EndpointId).HasFilter("state = 'running'").HasDatabaseName("ix_jobs_running_by_endpoint"); // per-endpoint limit
            j.HasIndex(x => new { x.TenantId, x.CreatedAt, x.Id });
            j.HasQueryFilter(TenantFilter, x => x.TenantId == CurrentTenantId);
        });

        modelBuilder.Entity<JobExecution>(e =>
        {
            e.ToTable("job_executions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.WorkerId).HasMaxLength(128);
            e.Property(x => x.Outcome).HasMaxLength(32);
            e.Property(x => x.ErrorKind).HasMaxLength(64);
            e.Property(x => x.ErrorMessage).HasMaxLength(1000);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.JobId, x.AttemptNumber });
            e.HasQueryFilter(TenantFilter, x => x.TenantId == CurrentTenantId);
        });

        modelBuilder.Entity<WorkerRecord>(w =>
        {
            w.ToTable("workers");
            w.HasKey(x => x.Id);
            w.Property(x => x.Id).HasMaxLength(128);
            w.Property(x => x.Host).HasMaxLength(128);
            w.Property(x => x.Version).HasMaxLength(64);
            w.Property(x => x.State).HasMaxLength(16);
        });

        modelBuilder.AddOutbox();
        modelBuilder.AddInbox();
    }
}
