namespace TraCaseSync.Core;

public sealed record LegacyCase(
    string? CaseNumber,
    string? ClientName,
    string? DebtAmount,
    string? StatusCode,
    string? AgentCode,
    string? LastModified);

public enum CaseStatus { New, Verified, Assigned, Closed }

public enum RecordOutcome { Created, Updated, Unchanged, Skipped, Failed }

public enum UpsertResult { Created, Updated }

public sealed record CrmCaseDto(
    string LogicsCaseId,
    string ClientFullName,
    decimal TaxDebtAmount,
    CaseStatus Status,
    string? AssignedAgentId,
    DateTime SourceLastModifiedUtc,
    string ContentHash);

public abstract record MapResult
{
    public sealed record Success(CrmCaseDto Case) : MapResult;
    public sealed record Failure(IReadOnlyList<string> Reasons) : MapResult;
}

public sealed record MigrationSummary(
    Guid BatchId, string CorrelationId, int Total, int Created, int Updated, int Unchanged, int Skipped, int Failed);
