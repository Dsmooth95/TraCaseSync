namespace TraCaseSync.Core;

public interface ILegacyCaseSource
{
    Task<IReadOnlyList<LegacyCase>> ReadAllAsync(CancellationToken ct = default);
}

public interface IDataverseClient
{
    Task<UpsertResult> UpsertByAlternateKeyAsync(CrmCaseDto dto, CancellationToken ct = default);
    Task<CrmCase?> GetByAlternateKeyAsync(string logicsCaseId, CancellationToken ct = default);
    Task<IReadOnlyList<CrmCase>> ListAsync(CancellationToken ct = default);
    Task<CrmCase?> GetByIdAsync(Guid crmRecordId, CancellationToken ct = default);
    /// <summary>Returns false when expectedVersion is stale.</summary>
    Task<bool> AssignAsync(CrmCase current, string agentId, int expectedVersion, CancellationToken ct = default);
    Task AddActivityAsync(Activity activity, CancellationToken ct = default);
}

public interface IMigrationStore
{
    Task AddBatchAsync(ImportBatch batch, CancellationToken ct = default);
    Task CompleteBatchAsync(ImportBatch batch, CancellationToken ct = default);
    Task AddResultsAsync(IReadOnlyList<ImportRecordResult> results, IReadOnlyList<FailedRecord> failures, CancellationToken ct = default);
    Task AddAuditAsync(AuditEvent audit, CancellationToken ct = default);
    Task<ImportBatch?> GetBatchAsync(Guid batchId, CancellationToken ct = default);
    Task<ImportBatch?> GetLatestBatchAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ImportRecordResult>> GetResultsAsync(Guid batchId, CancellationToken ct = default);
    Task<IReadOnlyList<FailedRecord>> GetFailedAsync(Guid batchId, CancellationToken ct = default);
    Task<IReadOnlyList<AuditEvent>> GetAuditEventsAsync(CancellationToken ct = default);
}

public interface IReconciliationReportWriter
{
    Task<string> WriteAsync(ReconciliationReport report, CancellationToken ct = default);
}
