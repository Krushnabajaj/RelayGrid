using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Npgsql;
using RelayGrid.FailureSimulator.Domain;

namespace RelayGrid.FailureSimulator.Infrastructure;

/// <summary>
/// Owns schema <c>simulator</c> (ADR-0003). Tenant-owned entities have a global query filter bound to the request's
/// tenant. The hook endpoint, which has no tenant, is the one caller that bypasses the filters, and only by scenario id.
/// </summary>
public sealed class SimulatorDbContext(DbContextOptions<SimulatorDbContext> options, ITenantContext tenant) : DbContext(options)
{
    public const string Schema = "simulator";

    /// <summary>Name of the tenant query filter, so the hook endpoint can bypass exactly this filter and nothing else.</summary>
    public const string TenantFilter = "Tenant";

    private static readonly JsonSerializerOptions ParamsJson = new(JsonSerializerDefaults.Web);

    public DbSet<Scenario> Scenarios => Set<Scenario>();

    public DbSet<ReceivedRequest> ReceivedRequests => Set<ReceivedRequest>();

    // Referenced by the query filters; EF Core re-evaluates it per context instance.
    private Guid CurrentTenantId => tenant.TenantId;

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", Schema))
            .UseSnakeCaseNamingConvention();

    /// <summary>
    /// Takes the next sequence number of a live scenario in one atomic statement, so concurrent requests can never get
    /// the same number. Returns null if the scenario no longer exists or has expired.
    /// </summary>
    public async Task<int?> TakeSequenceNumberAsync(Guid scenarioId, DateTimeOffset now, CancellationToken ct)
    {
        await Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = (NpgsqlCommand)Database.GetDbConnection().CreateCommand();
            command.CommandText =
                $"UPDATE {Schema}.scenarios SET received_count = received_count + 1 WHERE id = @id AND expires_at > @now RETURNING received_count";
            command.Parameters.AddWithValue("id", scenarioId);
            command.Parameters.AddWithValue("now", now);
            return await command.ExecuteScalarAsync(ct) is int sequence ? sequence : null;
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Scenario>(s =>
        {
            s.ToTable("scenarios");
            s.HasKey(x => x.Id);
            s.Property(x => x.Id).ValueGeneratedNever();
            s.Property(x => x.Name).HasMaxLength(Scenario.MaxNameLength);
            s.Property(x => x.Mode)
                .HasConversion(v => ScenarioModes.ToName(v), v => ScenarioModes.Parse(v))
                .HasMaxLength(32);
            s.Property(x => x.Params)
                .HasColumnType("jsonb")
                .HasConversion(
                    v => JsonSerializer.Serialize(v, ParamsJson),
                    v => JsonSerializer.Deserialize<ScenarioParameters>(v, ParamsJson)!,
                    new ValueComparer<ScenarioParameters>(
                        (a, b) => JsonSerializer.Serialize(a, ParamsJson) == JsonSerializer.Serialize(b, ParamsJson),
                        v => JsonSerializer.Serialize(v, ParamsJson).GetHashCode(StringComparison.Ordinal),
                        v => v));
            s.Property(x => x.SigningSecret).HasMaxLength(200);
            // The counter is only ever changed by TakeSequenceNumberAsync's UPDATE, never by SaveChanges.
            s.Property(x => x.ReceivedCount).Metadata.SetAfterSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Ignore);
            s.HasIndex(x => new { x.TenantId, x.CreatedAt, x.Id });
            s.HasIndex(x => x.ExpiresAt);
            s.HasQueryFilter(TenantFilter, x => x.TenantId == CurrentTenantId);
            s.HasMany<ReceivedRequest>().WithOne().HasForeignKey(r => r.ScenarioId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ReceivedRequest>(r =>
        {
            r.ToTable("received_requests");
            r.HasKey(x => x.Id);
            r.Property(x => x.Id).ValueGeneratedNever();
            r.Property(x => x.WebhookId).HasMaxLength(ReceivedRequest.MaxWebhookIdLength);
            r.HasIndex(x => new { x.ScenarioId, x.ReceivedAt, x.Id });
            r.HasQueryFilter(TenantFilter, x => x.TenantId == CurrentTenantId);
        });
    }
}
