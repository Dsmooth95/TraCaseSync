using System.Text.Json;
using TraCaseSync.Core;

namespace TraCaseSync.Tests;

public sealed class FakePublisher : ICaseEventPublisher
{
    public List<string> Batches { get; } = [];
    public List<BatchFailureNotification> Notifications { get; } = [];
    public List<(string Queue, string Body)> Poisoned { get; } = [];

    public Task PublishBatchAsync(CaseBatchMessage message, CancellationToken ct = default)
    {
        Batches.Add(JsonSerializer.Serialize(message, ApiResult.JsonOptions));
        return Task.CompletedTask;
    }

    public Task PublishFailureNotificationAsync(BatchFailureNotification notification, CancellationToken ct = default)
    {
        Notifications.Add(notification);
        return Task.CompletedTask;
    }

    public Task PublishPoisonAsync(string sourceQueue, string body, CancellationToken ct = default)
    {
        Poisoned.Add((sourceQueue, body));
        return Task.CompletedTask;
    }

    public async Task DrainAsync(TestHost host)
    {
        foreach (var message in Batches) await host.Get<MigrationQueueService>().HandleAsync(message);
    }
}
