using Microsoft.EntityFrameworkCore;

namespace RelayGrid.Messaging.Inbox;

/// <summary>
/// Records that a consumer processed a message, in the same transaction as the processing itself. A redelivered
/// duplicate finds its row and is acknowledged without being processed again (idempotent consumer, ADR-0005).
/// </summary>
public sealed class InboxMessage
{
    public string Consumer { get; set; } = string.Empty;

    public Guid MessageId { get; set; }

    public DateTimeOffset ProcessedAt { get; set; }
}

public static class InboxModelBuilderExtensions
{
    public static ModelBuilder AddInbox(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<InboxMessage>(i =>
        {
            i.ToTable("inbox");
            i.HasKey(x => new { x.Consumer, x.MessageId });
            i.Property(x => x.Consumer).HasMaxLength(100);
            i.HasIndex(x => x.ProcessedAt);
        });
        return modelBuilder;
    }
}
