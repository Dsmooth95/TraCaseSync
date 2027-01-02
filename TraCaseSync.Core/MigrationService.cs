using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace TraCaseSync.Core;

public sealed record QueuedMigration(ImportBatch Batch, IReadOnlyList<CaseBatchMessage> Messages);

public sealed class MigrationService(
    ILegacyCaseSource source,
    CaseSynchronizer synchronizer,
    IMigrationStore store,
    TimeProvider clock,
    ILogger<MigrationService> logger)
{
    public const int BatchSize = 20;
    public const string SupersededReason = "superseded duplicate";
    public const string TargetNewerReason = "target is newer";

    /// <summary>Runs every chunk inline.</summary>
    public async Task<MigrationSummary> RunAsync(string correlationId, CancellationToken ct = default)
    {
        var (batch, messages) = await StartAsync(correlationId, ct);
        foreach (var message in messages) batch = await ProcessAsync(message, ct);
        return new MigrationSummary(batch.BatchId, correlationId, batch.Total,
            batch.Created, batch.Updated, batch.Unchanged, batch.Skipped, batch.Failed);
    }

    /// <summary>Records a new batch and splits it into chunks of work.</summary>
    public async Task<QueuedMigration> StartAsync(string correlationId, CancellationToken ct = default)
    {
        var records = await source.ReadAllAsync(ct);
        var batch = new ImportBatch
        {
            BatchId = Guid.NewGuid(), CorrelationId = correlationId, StartedUtc = Now(),
            Total = records.Count, SourceHash = Hash(records),
        };
        await store.AddBatchAsync(batch, ct);
        logger.LogInformation("Migration batch {BatchId} started with {Count} records, correlation {CorrelationId}",
            batch.BatchId, batch.Total, correlationId);

        var messages = Enumerable.Range(0, records.Count).Chunk(BatchSize)
            .Select(c => new CaseBatchMessage(batch.BatchId, c[0], c.Length, correlationId))
            .ToList();
        if (messages.Count == 0) batch = await store.RefreshBatchAsync(batch.BatchId, Now(), ct);
        return new QueuedMigration(batch, messages);
    }

    /// <summary>Processes one chunk. Records that already have a result are not processed again.</summary>
    public async Task<ImportBatch> ProcessAsync(CaseBatchMessage message, CancellationToken ct = default)
    {
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = message.CorrelationId });

        var batch = await store.GetBatchAsync(message.BatchId, ct)
            ?? throw new InvalidOperationException($"Batch {message.BatchId} not found.");
        var records = await source.ReadAllAsync(ct);
        // A message holds positions, so the source must be the same one the batch was cut from.
        if (Hash(records) != batch.SourceHash)
            throw new InvalidOperationException($"Source changed since batch {batch.BatchId} was queued.");

        var plan = SourcePlan.Build(records);
        var done = (await store.GetResultsAsync(batch.BatchId, ct)).Select(r => r.SourceIndex).ToHashSet();
        foreach (var index in Enumerable.Range(message.Start, message.Count).Where(i => !done.Contains(i)))
        {
            var record = plan[index];
            var (outcome, reason) = await ProcessRecordAsync(record, batch.BatchId, message.CorrelationId, ct);
            await store.TryAddResultAsync(
                new ImportRecordResult { BatchId = batch.BatchId, SourceIndex = index, CaseNumber = record.CaseNumber, Outcome = outcome, Reason = reason },
                outcome == RecordOutcome.Failed
                    ? new FailedRecord { BatchId = batch.BatchId, CaseNumber = record.CaseNumber, Reasons = reason! }
                    : null,
                ct);
        }
        return await store.RefreshBatchAsync(batch.BatchId, Now(), ct);
    }

    private async Task<(RecordOutcome, string?)> ProcessRecordAsync(PlannedRecord record, Guid batchId, string correlationId, CancellationToken ct)
    {
        if (record.Superseded) return (RecordOutcome.Skipped, SupersededReason);
        try
        {
            var mapped = CaseMapper.Map(record.Source);
            if (mapped is MapResult.Failure failure) return (RecordOutcome.Failed, string.Join("; ", failure.Reasons));

            var dto = ((MapResult.Success)mapped).Case;
            return await synchronizer.ApplyAsync(dto, "migration", correlationId, batchId, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var status = (ex as HttpRequestException)?.StatusCode;
            var reason = status is HttpStatusCode code ? $"target error (HTTP {(int)code})" : $"processing error ({ex.GetType().Name})";
            logger.LogWarning("Case {CaseNumber} failed in batch {BatchId}: {Reason}", record.CaseNumber, batchId, reason);
            return (RecordOutcome.Failed, reason);
        }
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static string Hash(IReadOnlyList<LegacyCase> records) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(records)));
}
