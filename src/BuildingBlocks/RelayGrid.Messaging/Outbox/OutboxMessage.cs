using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RelayGrid.Contracts;
using RelayGrid.Observability;

namespace RelayGrid.Messaging.Outbox;

/// <summary>
/// A message waiting to be published (transactional outbox, ADR-0005). It is written in the same transaction as the
/// business change, so a message exists if and only if the change committed. <see cref="OutboxRelay{TContext}"/>
/// publishes it and marks it, at least once.
/// </summary>
public sealed class OutboxMessage
{
    private OutboxMessage()
    {
    }

    public Guid Id { get; private set; }

    public string MessageType { get; private set; } = string.Empty;

    public string Payload { get; private set; } = string.Empty;

    public string? TraceParent { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public int PublishAttempts { get; private set; }

    public string? LastError { get; private set; }

    public static OutboxMessage Create<T>(T message, DateTimeOffset now, string? traceParent = null)
        where T : IIntegrationMessage => new()
        {
            Id = message.MessageId,
            MessageType = message.MessageType,
            Payload = JsonSerializer.Serialize(message, MessageJson.Options),
            // Capturing the current span here is what lets one trace continue across the async hop (ADR-0005).
            TraceParent = traceParent ?? TraceContext.CurrentTraceParent(),
            CreatedAt = now,
        };

    internal OutgoingMessage ToOutgoing() => new(Id, MessageType, Payload, CreatedAt, TraceParent);

    internal void MarkPublished(DateTimeOffset now)
    {
        PublishedAt = now;
        PublishAttempts++;
        LastError = null;
    }

    internal void RecordFailure(string error)
    {
        PublishAttempts++;
        LastError = error.Length > 500 ? error[..500] : error;
    }
}

public static class OutboxModelBuilderExtensions
{
    /// <summary>Maps the outbox table into the owning service's schema.</summary>
    public static ModelBuilder AddOutbox(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutboxMessage>(o =>
        {
            o.ToTable("outbox");
            o.HasKey(x => x.Id);
            o.Property(x => x.Id).ValueGeneratedNever();
            o.Property(x => x.MessageType).HasMaxLength(100);
            // json (not jsonb): the message is published byte-for-byte as it was serialised.
            o.Property(x => x.Payload).HasColumnType("json");
            o.Property(x => x.TraceParent).HasMaxLength(64);
            o.Property(x => x.LastError).HasMaxLength(500);
            o.HasIndex(x => x.CreatedAt).HasFilter("published_at IS NULL").HasDatabaseName("ix_outbox_unpublished");
        });
        return modelBuilder;
    }
}
