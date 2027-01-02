using System.Collections.Concurrent;
using System.Text.Json;
using Azure.Storage.Queues;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

public sealed class AzureQueueCaseEventPublisher(string connectionString) : ICaseEventPublisher
{
    public Task PublishBatchAsync(CaseBatchMessage message, CancellationToken ct = default) =>
        SendAsync(QueueNames.Batches, JsonSerializer.Serialize(message, ApiResult.JsonOptions), ct);

    public Task PublishFailureNotificationAsync(BatchFailureNotification notification, CancellationToken ct = default) =>
        SendAsync(QueueNames.Notifications, JsonSerializer.Serialize(notification, ApiResult.JsonOptions), ct);

    public Task PublishPoisonAsync(string sourceQueue, string body, CancellationToken ct = default) =>
        SendAsync(sourceQueue + QueueNames.PoisonSuffix, body, ct);

    private async Task SendAsync(string queue, string body, CancellationToken ct)
    {
        // The Functions queue trigger expects Base64 by default.
        var client = new QueueClient(connectionString, queue, new QueueClientOptions { MessageEncoding = QueueMessageEncoding.Base64 });
        await client.CreateIfNotExistsAsync(cancellationToken: ct);
        await client.SendMessageAsync(body, ct);
    }
}

/// <summary>MOCK notifier. It only records and logs; nothing is sent anywhere.</summary>
public sealed class MockNotifier(ILogger<MockNotifier> logger) : INotifier
{
    private int _attempts;

    public int Attempts => _attempts;
    public int FailuresToInject { get; set; }
    public ConcurrentQueue<BatchFailureNotification> Sent { get; } = new();

    public Task NotifyAsync(BatchFailureNotification notification, CancellationToken ct = default)
    {
        if (Interlocked.Increment(ref _attempts) <= FailuresToInject)
            throw new HttpRequestException("MOCK notifier unavailable");
        Sent.Enqueue(notification);
        logger.LogWarning("MOCK notification: batch {BatchId} has {Failed} failed record(s), correlation {CorrelationId}",
            notification.BatchId, notification.Failed, notification.CorrelationId);
        return Task.CompletedTask;
    }
}

public sealed class RetryingNotifier(MockNotifier inner, TimeSpan baseDelay) : INotifier
{
    private readonly ResiliencePipeline _pipeline = new ResiliencePipelineBuilder()
        .AddRetry(new RetryStrategyOptions
        {
            MaxRetryAttempts = 3,
            Delay = baseDelay,
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            ShouldHandle = new PredicateBuilder().Handle<HttpRequestException>(),
        })
        .Build();

    public async Task NotifyAsync(BatchFailureNotification notification, CancellationToken ct = default) =>
        await _pipeline.ExecuteAsync(async token => await inner.NotifyAsync(notification, token), ct);
}
