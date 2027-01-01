using Microsoft.EntityFrameworkCore;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

public sealed class EfMigrationStore(IDbContextFactory<AppDbContext> factory) : IMigrationStore
{
    public Task AddBatchAsync(ImportBatch batch, CancellationToken ct = default) =>
        SaveAsync(db => db.Add(batch), ct);

    public Task CompleteBatchAsync(ImportBatch batch, CancellationToken ct = default) =>
        SaveAsync(db => db.Update(batch), ct);

    public Task AddResultsAsync(IReadOnlyList<ImportRecordResult> results, IReadOnlyList<FailedRecord> failures, CancellationToken ct = default) =>
        SaveAsync(db =>
        {
            db.AddRange(results);
            db.AddRange(failures);
        }, ct);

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
        return await db.ImportRecordResults.AsNoTracking().Where(r => r.BatchId == batchId).OrderBy(r => r.Id).ToListAsync(ct);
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
