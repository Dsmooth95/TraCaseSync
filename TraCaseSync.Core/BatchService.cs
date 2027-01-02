namespace TraCaseSync.Core;

public sealed class BatchService(
    MigrationService migration, ReconciliationService reconciliation, IMigrationStore store, AccessPolicy access)
{
    public async Task<ApiResult> StartAsync(string? apiKey, string? role, string correlationId, CancellationToken ct = default) =>
        access.Check(apiKey, role, correlationId)
        ?? ApiResult.Ok(await migration.RunAsync(correlationId, ct));

    public async Task<ApiResult> GetAsync(string batchId, string? apiKey, string? role, string correlationId, CancellationToken ct = default) =>
        access.Check(apiKey, role, correlationId) is { } denied ? denied :
        await FindAsync(batchId, ct) is { } batch ? ApiResult.Ok(batch) : NotFound(correlationId);

    public async Task<ApiResult> ReconcileAsync(string batchId, string? apiKey, string? role, string correlationId, CancellationToken ct = default) =>
        access.Check(apiKey, role, correlationId) is { } denied ? denied :
        await FindAsync(batchId, ct) is { } batch
            ? ApiResult.Ok(await reconciliation.RunAsync(batch.BatchId, ct))
            : NotFound(correlationId);

    private async Task<ImportBatch?> FindAsync(string batchId, CancellationToken ct) =>
        Guid.TryParse(batchId, out var id) ? await store.GetBatchAsync(id, ct) : null;

    private static ApiResult NotFound(string correlationId) => ApiResult.Problem(404, "Batch not found", correlationId);
}
