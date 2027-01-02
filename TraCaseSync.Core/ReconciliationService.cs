namespace TraCaseSync.Core;

public sealed record FieldMismatch(string CaseNumber, string Field);

public sealed record ReconciliationCounts(
    int SourceRecords, int ExpectedInTarget, int ActuallyInTarget,
    int Created, int Updated, int Unchanged, int Skipped, int Failed);

public sealed record ReconciliationReport(
    Guid BatchId,
    ReconciliationCounts Counts,
    IReadOnlyList<string> MissingInTarget,
    IReadOnlyList<string> NotInSource,
    IReadOnlyList<FieldMismatch> Mismatches,
    bool Passed,
    IReadOnlyList<string> Reasons);

public sealed class ReconciliationService(
    ILegacyCaseSource source,
    IDataverseClient target,
    IMigrationStore store,
    IReconciliationReportWriter writer,
    SystemOfRecordOptions ownership)
{
    public async Task<ReconciliationReport> RunAsync(Guid batchId, CancellationToken ct = default)
    {
        var batch = await store.GetBatchAsync(batchId, ct)
            ?? throw new InvalidOperationException($"Batch {batchId} not found.");
        var targetNewer = (await store.GetResultsAsync(batchId, ct))
            .Where(r => r.Reason == MigrationService.TargetNewerReason)
            .Select(r => r.CaseNumber)
            .ToHashSet();

        var plan = SourcePlan.Build(await source.ReadAllAsync(ct));
        var expected = plan.Where(p => !p.Superseded)
            .Select(p => CaseMapper.Map(p.Source))
            .OfType<MapResult.Success>()
            .Select(s => s.Case)
            .ToList();
        var actual = (await target.ListAsync(ct)).ToDictionary(c => c.LogicsCaseId);
        var sourceIds = plan.Select(p => p.CaseNumber).ToHashSet();

        var missing = expected.Where(e => !actual.ContainsKey(e.LogicsCaseId)).Select(e => e.LogicsCaseId).Order().ToList();
        var extra = actual.Keys.Where(k => !sourceIds.Contains(k)).Order().ToList();
        var mismatches = new List<FieldMismatch>();
        foreach (var e in expected)
        {
            if (targetNewer.Contains(e.LogicsCaseId) || !actual.TryGetValue(e.LogicsCaseId, out var a)) continue;
            void Check(bool same, string field)
            {
                if (!same) mismatches.Add(new FieldMismatch(e.LogicsCaseId, field));
            }
            // Fields Dataverse owns are expected to differ from Logics.
            void CheckIfLogicsOwns(bool same, string field)
            {
                if (SystemOfRecordPolicy.OwnerOf(field, ownership.CutoverComplete) == SystemOfRecord.Logics) Check(same, field);
            }
            CheckIfLogicsOwns(a.ClientFullName == e.ClientFullName, nameof(CrmCase.ClientFullName));
            CheckIfLogicsOwns(a.TaxDebtAmount == e.TaxDebtAmount, nameof(CrmCase.TaxDebtAmount));
        }

        var reasons = new List<string>();
        if (batch.FinishedUtc is null) reasons.Add("batch did not finish");
        var processed = batch.Created + batch.Updated + batch.Unchanged + batch.Skipped + batch.Failed;
        if (processed != plan.Count) reasons.Add($"batch processed {processed} records but source has {plan.Count}");
        if (missing.Count > 0) reasons.Add($"{missing.Count} record(s) missing in target");
        if (extra.Count > 0) reasons.Add($"{extra.Count} record(s) in target but not in source");
        if (mismatches.Count > 0) reasons.Add($"{mismatches.Count} field mismatch(es)");

        var counts = new ReconciliationCounts(plan.Count, expected.Count, actual.Count,
            batch.Created, batch.Updated, batch.Unchanged, batch.Skipped, batch.Failed);
        var report = new ReconciliationReport(batchId, counts, missing, extra, mismatches, reasons.Count == 0, reasons);
        await writer.WriteAsync(report, ct);
        return report;
    }
}
