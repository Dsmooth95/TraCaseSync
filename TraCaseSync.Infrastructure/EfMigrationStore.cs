using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

public sealed class EfMigrationStore(IDbContextFactory<AppDbContext> factory) : IMigrationStore
{
    public Task AddBatchAsync(ImportBatch batch, CancellationToken ct = default) =>
        SaveAsync(db => db.Add(batch), ct);

    public async Task<ImportBatch> RefreshBatchAsync(Guid batchId, DateTime now, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var results = db.ImportRecordResults.Where(r => r.BatchId == batchId);
        var batch = db.ImportBatches.Where(b => b.BatchId == batchId);
        // One statement per update, so two workers cannot overwrite each other with stale counts.
        await batch.ExecuteUpdateAsync(s => s
            .SetProperty(b => b.Created, b => results.Count(r => r.Outcome == RecordOutcome.Created))
            .SetProperty(b => b.Updated, b => results.Count(r => r.Outcome == RecordOutcome.Updated))
            .SetProperty(b => b.Unchanged, b => results.Count(r => r.Outcome == RecordOutcome.Unchanged))
            .SetProperty(b => b.Skipped, b => results.Count(r => r.Outcome == RecordOutcome.Skipped))
            .SetProperty(b => b.Failed, b => results.Count(r => r.Outcome == RecordOutcome.Failed)), ct);
        await batch.Where(b => b.FinishedUtc == null && results.Count() == b.Total)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.FinishedUtc, now), ct);
        return await batch.AsNoTracking().SingleAsync(ct);
    }

    public async Task MarkNotifiedAsync(Guid batchId, DateTime now, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.ImportBatches.Where(b => b.BatchId == batchId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.NotifiedUtc, now), ct);
    }

    public async Task<bool> TryAddResultAsync(ImportRecordResult result, FailedRecord? failure, CancellationToken ct = default)
    {
        try
        {
            await SaveAsync(db =>
            {
                db.Add(result);
                if (failure is not null) db.Add(failure);
            }, ct);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            return false;
        }
    }

    public Task AddAuditAsync(AuditEvent audit, CancellationToken ct = default) =>
        SaveAsync(db => db.Add(audit), ct);

    public async Task<ImportBatch?> GetBatchAsync(Guid batchId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ImportBatches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchId == batchId, ct);
    }

    public async Task<ImportBatch?> GetLatestBatchAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ImportBatches.AsNoTracking().OrderByDescending(b => b.StartedUtc).FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<ImportRecordResult>> GetResultsAsync(Guid batchId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ImportRecordResults.AsNoTracking().Where(r => r.BatchId == batchId).OrderBy(r => r.SourceIndex).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<FailedRecord>> GetFailedAsync(Guid batchId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.FailedRecords.AsNoTracking().Where(r => r.BatchId == batchId).OrderBy(r => r.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AuditEvent>> GetAuditEventsAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.AuditEvents.AsNoTracking().OrderBy(a => a.Id).ToListAsync(ct);
    }

    private async Task SaveAsync(Action<AppDbContext> change, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        change(db);
        await db.SaveChangesAsync(ct);
    }
}
