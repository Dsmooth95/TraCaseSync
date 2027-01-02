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
    /// <summary>Recounts a batch from its results and marks it finished once every record has one.</summary>
    Task<ImportBatch> RefreshBatchAsync(Guid batchId, DateTime now, CancellationToken ct = default);
    Task MarkNotifiedAsync(Guid batchId, DateTime now, CancellationToken ct = default);
    /// <summary>Returns false when this record of the batch already has a result.</summary>
    Task<bool> TryAddResultAsync(ImportRecordResult result, FailedRecord? failure, CancellationToken ct = default);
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
