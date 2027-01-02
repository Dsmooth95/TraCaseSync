namespace TraCaseSync.Core;

/// <summary>Detail held by the legacy system. Name and amount are authoritative there until cutover.</summary>
public sealed record LogicsCaseDetail(
    string LogicsCaseId,
    string ClientFullName,
    decimal TaxDebtAmount,
    IReadOnlyList<int> TaxYearsOwed,
    string IrsCaseType,
    decimal LegacyBalance,
    DateOnly LastContactDate);

public interface ILogicsCaseClient
{
    /// <summary>Returns null when Logics has no such case; throws when Logics is unavailable.</summary>
    Task<LogicsCaseDetail?> GetCaseDetailAsync(string logicsCaseId, CancellationToken ct = default);
}

public enum ActivityType { Call, Note }

public sealed class Activity
{
    public Guid Id { get; set; }
    public Guid CrmRecordId { get; set; }
    public ActivityType Type { get; set; }
    public required string Summary { get; set; }
    public required string CreatedBy { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public required string CorrelationId { get; set; }
}
