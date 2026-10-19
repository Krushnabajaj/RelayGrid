using Microsoft.EntityFrameworkCore;
using RelayGrid.Contracts;
using RelayGrid.Messaging.Consuming;
using RelayGrid.WebhookService.Domain;

namespace RelayGrid.WebhookService.Infrastructure;

/// <summary>
/// Records attempt results reported by the Job Service and moves the delivery's state machine. Runs inside the
/// consumer's transaction, after the inbox check, so a redelivered message never records an attempt twice.
/// </summary>
internal sealed class AttemptCompletedHandler(WebhooksDbContext db, TimeProvider clock, ILogger<AttemptCompletedHandler> logger)
    : IMessageHandler<DeliveryAttemptCompletedV1>
{
    public async Task HandleAsync(DeliveryAttemptCompletedV1 message, CancellationToken ct)
    {
        // Consumers run without a request tenant; the message's tenant is checked against the row instead.
        // FOR UPDATE: results are handled concurrently, so two for the same delivery take turns on its row, and the
        // generation/attempt guards in ApplyAttemptResult decide the outcome whatever order they arrive in.
        var delivery = await db.Deliveries
            .FromSql($"SELECT * FROM webhooks.deliveries WHERE id = {message.DeliveryId} FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);
        if (delivery is null || delivery.TenantId != message.TenantId)
        {
            logger.LogWarning("Attempt result {MessageId} refers to unknown delivery {DeliveryId}; ignored", message.MessageId, message.DeliveryId);
            return;
        }

        db.DeliveryAttempts.Add(DeliveryAttempt.Record(
            delivery, message.MessageId, message.JobId, message.ReplayGeneration, message.AttemptNumber, message.Outcome, message.StatusCode, message.DurationMs,
            message.ErrorKind, message.ErrorMessage, message.ResponseSnippet, message.StartedAt, message.FinishedAt, message.Superseded, message.TraceId));

        var applied = delivery.ApplyAttemptResult(
            message.ReplayGeneration,
            message.AttemptNumber,
            message.Superseded,
            DeliveryStates.Parse(message.ResultingState),
            message.StatusCode,
            message.ErrorMessage,
            message.NextAttemptAt,
            clock.GetUtcNow());

        if (!applied)
        {
            logger.LogInformation(
                "Attempt {Attempt} (generation {Generation}, superseded {Superseded}) for {DeliveryId} recorded as history only; delivery is {State}",
                message.AttemptNumber, message.ReplayGeneration, message.Superseded, message.DeliveryId, DeliveryStates.ToName(delivery.State));
        }
    }
}
