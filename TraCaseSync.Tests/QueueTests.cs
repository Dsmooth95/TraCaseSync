using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TraCaseSync.Core;
using TraCaseSync.Infrastructure;
using static TraCaseSync.Tests.TestHost;

namespace TraCaseSync.Tests;

public class QueueTests : IAsyncLifetime
{
    private readonly TestHost _host = new();
    private MigrationQueueService Worker => _host.Get<MigrationQueueService>();

    public Task InitializeAsync() => _host.InitializeAsync();
    public Task DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Queues_one_message_per_20_records_without_client_data()
    {
        _host.Records.AddRange(Enumerable.Range(1, 45).Select(i => Case($"LGX-{i}", name: "Zelda Quibble")));

        await Worker.QueueAsync("corr-1");

        Assert.Equal(3, _host.Queue.Batches.Count);
        Assert.All(_host.Queue.Batches, m => Assert.Equal(
            ["batchId", "start", "count", "correlationId"],
            JsonDocument.Parse(m).RootElement.EnumerateObject().Select(p => p.Name)));
        Assert.Equal(0, _host.Faults.Writes);
    }

    [Fact]
    public async Task Message_delivered_twice_writes_nothing_more()
    {
        _host.Records.AddRange([Case("LGX-1"), Case("LGX-2", amount: "abc")]);
        var batchId = (await Worker.QueueAsync("corr-1")).Batch.BatchId;
        var message = Assert.Single(_host.Queue.Batches);

        await Worker.HandleAsync(message);
        await Worker.HandleAsync(message);

        var batch = (await _host.Store.GetBatchAsync(batchId))!;
        Assert.Equal((1, 1), (batch.Created, batch.Failed));
        Assert.NotNull(batch.FinishedUtc);
        Assert.Equal(1, _host.Faults.Writes);
        Assert.Equal(2, (await _host.Store.GetResultsAsync(batchId)).Count);
        Assert.Single(await _host.Store.GetFailedAsync(batchId));
        Assert.Single(await _host.Store.GetAuditEventsAsync());
        Assert.Single(_host.Queue.Notifications);
    }

    [Fact]
    public async Task Redelivery_after_a_partial_run_finishes_only_the_rest()
    {
        _host.Records.AddRange([Case("LGX-1"), Case("LGX-2")]);
        var batchId = (await Worker.QueueAsync("corr-1")).Batch.BatchId;
        await _host.Store.TryAddResultAsync(
            new ImportRecordResult { BatchId = batchId, SourceIndex = 0, CaseNumber = "LGX-1", Outcome = RecordOutcome.Created }, null);

        await Worker.HandleAsync(_host.Queue.Batches[0]);

        Assert.Equal(1, _host.Faults.Writes);
        Assert.Equal(2, (await _host.Store.GetBatchAsync(batchId))!.Created);
    }

    [Fact]
    public async Task Failing_message_throws_on_each_of_the_five_deliveries()
    {
        _host.Records.Add(Case());
        await Worker.QueueAsync("corr-1");
        _host.Records[0] = Case(amount: "999");

        for (var delivery = 1; delivery <= 5; delivery++)
            await Assert.ThrowsAsync<InvalidOperationException>(() => Worker.HandleAsync(_host.Queue.Batches[0]));

        Assert.Equal(0, _host.Faults.Writes);
        var host = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "host.json")));
        Assert.Equal(5, host.RootElement.GetProperty("extensions").GetProperty("queues").GetProperty("maxDequeueCount").GetInt32());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"batchId":"nope"}""")]
    [InlineData("""{"batchId":"6f1c1d2e-0000-0000-0000-000000000001","start":-1,"count":500,"correlationId":"c"}""")]
    public async Task Malformed_message_is_set_aside(string body)
    {
        await Worker.HandleAsync(body);

        Assert.Equal((QueueNames.Batches, body), Assert.Single(_host.Queue.Poisoned));
    }

    [Fact]
    public async Task Clean_batch_sends_no_notification()
    {
        _host.Records.Add(Case());
        await Worker.QueueAsync("corr-1");

        await _host.Queue.DrainAsync(_host);

        Assert.Empty(_host.Queue.Notifications);
    }

    [Theory]
    [InlineData(2, true, 3)]
    [InlineData(99, false, 4)]
    public async Task Notifier_retries(int failures, bool delivered, int attempts)
    {
        var notifier = _host.Get<MockNotifier>();
        notifier.FailuresToInject = failures;
        var body = JsonSerializer.Serialize(new BatchFailureNotification(Guid.NewGuid(), 1, "corr-1"), ApiResult.JsonOptions);

        var error = await Record.ExceptionAsync(() => _host.Get<NotificationService>().HandleAsync(body));

        Assert.Equal(delivered, error is null);
        Assert.Equal(delivered ? 1 : 0, notifier.Sent.Count);
        Assert.Equal(attempts, notifier.Attempts);
    }

    [Theory]
    [InlineData("old-secret", "old-secret", 201)]
    [InlineData(TestHost.Secret, "old-secret", 201)]
    [InlineData("old-secret", null, 401)]
    public async Task Webhook_accepts_two_secrets_during_rotation(string signedWith, string? previous, int status)
    {
        var host = new TestHost { PreviousWebhookSecret = previous };
        await host.InitializeAsync();
        try
        {
            Assert.Equal(status, (await new ApiClient(host).Webhook(Case(), secret: signedWith)).Status);
        }
        finally
        {
            await host.DisposeAsync();
        }
    }
}
