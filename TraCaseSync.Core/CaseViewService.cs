using Microsoft.Extensions.Logging;

namespace TraCaseSync.Core;

public sealed record DataverseFields(string Source, CaseStatus Status, string? AssignedAgentId);
public sealed record ClientFields(string Source, string ClientFullName, decimal TaxDebtAmount);
public sealed record LogicsFields(
    string Source, IReadOnlyList<int> TaxYearsOwed, string IrsCaseType, decimal LegacyBalance, DateOnly LastContactDate);

public sealed record CaseView(
    Guid CrmRecordId, string LogicsCaseId, int Version,
    DataverseFields Dataverse, ClientFields Client, LogicsFields? Logics,
    bool Degraded, IReadOnlyList<string> Warnings);

public sealed class CaseViewService(
    IDataverseClient dataverse,
    ILogicsCaseClient logics,
    DataverseCaseCache cache,
    SystemOfRecordOptions options,
    ILogger<CaseViewService> logger)
{
    public async Task<CaseView?> GetAsync(string idOrLegacyId, CancellationToken ct = default)
    {
        var record = await FindCachedAsync(idOrLegacyId, ct);
        if (record is null) return null;

        LogicsCaseDetail? detail = null;
        string? problem = null;
        try
        {
            detail = await logics.GetCaseDetailAsync(record.LogicsCaseId, ct);
            if (detail is null) problem = "Case not found in Logics";
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            problem = "Logics is unavailable";
            logger.LogWarning("Logics lookup failed for {LogicsCaseId}: {Error}", record.LogicsCaseId, ex.GetType().Name);
        }

        var clientOwner = SystemOfRecordPolicy.OwnerOf(nameof(CrmCase.ClientFullName), options.CutoverComplete);
        var client = clientOwner == SystemOfRecord.Logics && detail is not null
            ? new ClientFields("Logics", detail.ClientFullName, detail.TaxDebtAmount)
            : new ClientFields(
                clientOwner == SystemOfRecord.Dataverse ? "Dataverse" : "Dataverse copy (not authoritative)",
                record.ClientFullName, record.TaxDebtAmount);

        var warnings = new List<string>();
        if (problem is not null)
        {
            warnings.Add($"{problem}. Missing fields: TaxYearsOwed, IrsCaseType, LegacyBalance, LastContactDate.");
            if (clientOwner == SystemOfRecord.Logics)
                warnings.Add("ClientFullName and TaxDebtAmount are the Dataverse copy and may be out of date.");
        }

        return new CaseView(
            record.CrmRecordId, record.LogicsCaseId, record.Version,
            new DataverseFields("Dataverse", record.Status, record.AssignedAgentId),
            client,
            detail is null ? null : new LogicsFields("Logics", detail.TaxYearsOwed, detail.IrsCaseType, detail.LegacyBalance, detail.LastContactDate),
            problem is not null,
            warnings);
    }

    private async Task<CrmCase?> FindCachedAsync(string idOrLegacyId, CancellationToken ct)
    {
        var key = Guid.TryParse(idOrLegacyId, out var guid) ? guid.ToString() : CaseMapper.NormalizeCaseNumber(idOrLegacyId);
        if (key is null) return null;
        if (cache.TryGet(key, out var cached)) return cached;

        var record = await dataverse.FindAsync(key, ct);
        if (record is not null) cache.Set(record);
        return record;
    }
}

public static class DataverseLookup
{
    public static async Task<CrmCase?> FindAsync(this IDataverseClient dataverse, string idOrLegacyId, CancellationToken ct = default)
    {
        if (Guid.TryParse(idOrLegacyId, out var guid)) return await dataverse.GetByIdAsync(guid, ct);
        var logicsId = CaseMapper.NormalizeCaseNumber(idOrLegacyId);
        return logicsId is null ? null : await dataverse.GetByAlternateKeyAsync(logicsId, ct);
    }
}
