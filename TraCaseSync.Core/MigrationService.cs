using System.Net;
using Microsoft.Extensions.Logging;

namespace TraCaseSync.Core;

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

    public async Task<MigrationSummary> RunAsync(string correlationId, CancellationToken ct = default)
    {
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId });

        var plan = SourcePlan.Build(await source.ReadAllAsync(ct));
        var batch = new ImportBatch { BatchId = Guid.NewGuid(), CorrelationId = correlationId, StartedUtc = Now() };
        await store.AddBatchAsync(batch, ct);
        logger.LogInformation("Migration batch {BatchId} started with {Count} records", batch.BatchId, plan.Count);

        foreach (var chunk in plan.Chunk(BatchSize))
        {
            var results = new List<ImportRecordResult>();
            var failures = new List<FailedRecord>();
            foreach (var record in chunk)
            {
                var (outcome, reason) = await ProcessAsync(record, batch, correlationId, ct);
                results.Add(new ImportRecordResult { BatchId = batch.BatchId, CaseNumber = record.CaseNumber, Outcome = outcome, Reason = reason });
                if (outcome == RecordOutcome.Failed)
                    failures.Add(new FailedRecord { BatchId = batch.BatchId, CaseNumber = record.CaseNumber, Reasons = reason! });
                Count(batch, outcome);
            }
            await store.AddResultsAsync(results, failures, ct);
        }

        batch.FinishedUtc = Now();
        await store.CompleteBatchAsync(batch, ct);
        logger.LogInformation("Migration batch {BatchId} finished", batch.BatchId);
        return new MigrationSummary(batch.BatchId, correlationId, plan.Count,
            batch.Created, batch.Updated, batch.Unchanged, batch.Skipped, batch.Failed);
    }

    private async Task<(RecordOutcome, string?)> ProcessAsync(PlannedRecord record, ImportBatch batch, string correlationId, CancellationToken ct)
    {
        if (record.Superseded) return (RecordOutcome.Skipped, SupersededReason);
        try
        {
            var mapped = CaseMapper.Map(record.Source);
            if (mapped is MapResult.Failure failure) return (RecordOutcome.Failed, string.Join("; ", failure.Reasons));

            var dto = ((MapResult.Success)mapped).Case;
            return await synchronizer.ApplyAsync(dto, "migration", correlationId, batch.BatchId, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var status = (ex as HttpRequestException)?.StatusCode;
            var reason = status is HttpStatusCode code ? $"target error (HTTP {(int)code})" : $"processing error ({ex.GetType().Name})";
            logger.LogWarning("Case {CaseNumber} failed in batch {BatchId}: {Reason}", record.CaseNumber, batch.BatchId, reason);
            return (RecordOutcome.Failed, reason);
        }
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static void Count(ImportBatch batch, RecordOutcome outcome)
    {
        switch (outcome)
        {
            case RecordOutcome.Created: batch.Created++; break;
            case RecordOutcome.Updated: batch.Updated++; break;
            case RecordOutcome.Unchanged: batch.Unchanged++; break;
            case RecordOutcome.Skipped: batch.Skipped++; break;
            default: batch.Failed++; break;
        }
    }
}
