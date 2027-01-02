namespace TraCaseSync.Core;

public enum SystemOfRecord { Dataverse, Logics }

public sealed record SystemOfRecordOptions(bool CutoverComplete);

/// <summary>
/// Dataverse owns: Status, AssignedAgentId, Activities, audit events, permissions.
/// Logics owns: TaxYearsOwed, IrsCaseType, LegacyBalance, LastContactDate.
/// ClientFullName and TaxDebtAmount: Logics until cutover, Dataverse after.
/// </summary>
public static class SystemOfRecordPolicy
{
    public static SystemOfRecord OwnerOf(string field, bool cutoverComplete) => field switch
    {
        "Status" or "AssignedAgentId" or "Activities" or "AuditEvents" or "Permissions" => SystemOfRecord.Dataverse,
        "TaxYearsOwed" or "IrsCaseType" or "LegacyBalance" or "LastContactDate" => SystemOfRecord.Logics,
        "ClientFullName" or "TaxDebtAmount" => cutoverComplete ? SystemOfRecord.Dataverse : SystemOfRecord.Logics,
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, "No owner defined."),
    };
}
