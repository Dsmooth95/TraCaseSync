namespace TraCaseSync.Core;

// Messages carry IDs and positions only, never client data.
public sealed record CaseBatchMessage(Guid BatchId, int Start, int Count, string CorrelationId);

public sealed record BatchFailureNotification(Guid BatchId, int Failed, string CorrelationId);

public static class QueueNames
{
    public const string Batches = "migration-batches";
    public const string Notifications = "batch-notifications";
    public const string PoisonSuffix = "-poison";
}

public interface ICaseEventPublisher
{
    Task PublishBatchAsync(CaseBatchMessage message, CancellationToken ct = default);
    Task PublishFailureNotificationAsync(BatchFailureNotification notification, CancellationToken ct = default);
    /// <summary>Sets aside a message that can never be processed.</summary>
    Task PublishPoisonAsync(string sourceQueue, string body, CancellationToken ct = default);
}

public interface INotifier
{
    Task NotifyAsync(BatchFailureNotification notification, CancellationToken ct = default);
}
