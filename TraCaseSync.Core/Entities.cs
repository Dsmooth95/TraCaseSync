namespace TraCaseSync.Core;

public sealed class CrmCase
{
    public Guid CrmRecordId { get; set; }
    public required string LogicsCaseId { get; set; }
    public required string ClientFullName { get; set; }
    public decimal TaxDebtAmount { get; set; }
    public CaseStatus Status { get; set; }
    public string? AssignedAgentId { get; set; }
    public DateTime SourceLastModifiedUtc { get; set; }
    public required string ContentHash { get; set; }
    public int Version { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class ImportBatch
{
    public Guid BatchId { get; set; }
    public required string CorrelationId { get; set; }
    public DateTime StartedUtc { get; set; }
    public DateTime? FinishedUtc { get; set; }
    public int Total { get; set; }
    public string SourceHash { get; set; } = "";
    public DateTime? NotifiedUtc { get; set; }
    public int Created { get; set; }
    public int Updated { get; set; }
    public int Unchanged { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
}

public sealed class ImportRecordResult
{
    public int Id { get; set; }
    public Guid BatchId { get; set; }
    public int SourceIndex { get; set; }
    public required string CaseNumber { get; set; }
    public RecordOutcome Outcome { get; set; }
    public string? Reason { get; set; }
}

public sealed class FailedRecord
{
    public int Id { get; set; }
    public Guid BatchId { get; set; }
    public required string CaseNumber { get; set; }
    public required string Reasons { get; set; }
}

public sealed class AuditEvent
{
    public int Id { get; set; }
    public required string CorrelationId { get; set; }
    public required string Actor { get; set; }
    public required string Action { get; set; }
    public required string Metadata { get; set; }
    public DateTime OccurredUtc { get; set; }
}
