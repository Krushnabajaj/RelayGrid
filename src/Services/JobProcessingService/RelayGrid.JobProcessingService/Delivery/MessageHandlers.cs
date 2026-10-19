using RelayGrid.Contracts;
using RelayGrid.JobProcessingService.Dispatch;
using RelayGrid.Messaging.Consuming;

namespace RelayGrid.JobProcessingService.Delivery;

/// <summary>Creates the delivery job (idempotent on its dedup key) and wakes the dispatcher once it's committed.</summary>
internal sealed class DeliveryRequestedHandler(JobStore store, AfterCommit afterCommit, DispatchSignal signal, ILogger<DeliveryRequestedHandler> logger)
    : IMessageHandler<DeliveryRequestedV1>
{
    public async Task HandleAsync(DeliveryRequestedV1 message, CancellationToken ct)
    {
        if (await store.CreateDeliveryJobAsync(message, ct))
        {
            afterCommit.Add(signal.Notify);
        }
        else
        {
            logger.LogInformation("Job for {DedupKey} already exists; request ignored", message.DedupKey);
        }
    }
}

internal sealed class DeliveryCancelRequestedHandler(JobStore store, ILogger<DeliveryCancelRequestedHandler> logger) : IMessageHandler<DeliveryCancelRequestedV1>
{
    public async Task HandleAsync(DeliveryCancelRequestedV1 message, CancellationToken ct)
    {
        var affected = await store.RequestCancelAsync(message.DeliveryId, message.ReplayGeneration, ct);
        logger.LogInformation("Cancel requested for delivery {DeliveryId} (generation {Generation}): {Affected} job(s) affected", message.DeliveryId, message.ReplayGeneration, affected);
    }
}
