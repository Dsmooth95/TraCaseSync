using System.Text;
using Microsoft.Extensions.Logging;

namespace TraCaseSync.Core;

// Handlers throw to ask for redelivery. The host moves a message to the poison queue after maxDequeueCount tries.
public sealed class MigrationQueueService(
    MigrationService migration,
    ICaseEventPublisher publisher,
    IMigrationStore store,
    TimeProvider clock,
    ILogger<MigrationQueueService> logger)
{
    public async Task<QueuedMigration> QueueAsync(string correlationId, CancellationToken ct = default)
    {
        var queued = await migration.StartAsync(correlationId, ct);
        foreach (var message in queued.Messages) await publisher.PublishBatchAsync(message, ct);
        return queued;
    }

    public async Task HandleAsync(string body, CancellationToken ct = default)
    {
        var message = ApiResult.Read<CaseBatchMessage>(Encoding.UTF8.GetBytes(body));
        if (message is null || message.BatchId == Guid.Empty || string.IsNullOrWhiteSpace(message.CorrelationId)
            || message.Start < 0 || message.Count is < 1 or > MigrationService.BatchSize)
        {
            logger.LogError("Malformed migration message moved to the poison queue");
            await publisher.PublishPoisonAsync(QueueNames.Batches, body, ct);
            return;
        }

        using var scope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = message.CorrelationId });
        logger.LogInformation("Processing batch {BatchId} from record {Start}, correlation {CorrelationId}",
            message.BatchId, message.Start, message.CorrelationId);
        var batch = await migration.ProcessAsync(message, ct);

        // Marked only after publishing, so a failed publish is tried again on redelivery.
        if (batch is { FinishedUtc: not null, Failed: > 0, NotifiedUtc: null })
        {
            await publisher.PublishFailureNotificationAsync(
                new BatchFailureNotification(batch.BatchId, batch.Failed, batch.CorrelationId), ct);
            await store.MarkNotifiedAsync(batch.BatchId, clock.GetUtcNow().UtcDateTime, ct);
        }
    }
}

public sealed class NotificationService(INotifier notifier, ICaseEventPublisher publisher, ILogger<NotificationService> logger)
{
    public async Task HandleAsync(string body, CancellationToken ct = default)
    {
        var notification = ApiResult.Read<BatchFailureNotification>(Encoding.UTF8.GetBytes(body));
        if (notification is null || notification.BatchId == Guid.Empty || string.IsNullOrWhiteSpace(notification.CorrelationId))
        {
            logger.LogError("Malformed notification moved to the poison queue");
            await publisher.PublishPoisonAsync(QueueNames.Notifications, body, ct);
            return;
        }

        using var scope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = notification.CorrelationId });
        await notifier.NotifyAsync(notification, ct);
    }
}
