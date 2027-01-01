namespace TraCaseSync.Core;

public sealed record PlannedRecord(LegacyCase Source, string CaseNumber, bool Superseded);

public static class SourcePlan
{
    // Latest LastModified wins; an invalid date counts as oldest; ties go to the later row.
    public static IReadOnlyList<PlannedRecord> Build(IReadOnlyList<LegacyCase> records)
    {
        var keys = records.Select(r => CaseMapper.NormalizeCaseNumber(r.CaseNumber)).ToList();
        var winners = records
            .Select((record, index) => (record, index, key: keys[index]))
            .Where(x => x.key is not null)
            .GroupBy(x => x.key!)
            .Select(g => g.OrderBy(x => CaseMapper.ParseDate(x.record.LastModified) ?? DateTime.MinValue)
                          .ThenBy(x => x.index)
                          .Last().index)
            .ToHashSet();

        return records
            .Select((r, i) => new PlannedRecord(r, keys[i] ?? (r.CaseNumber ?? "").Trim(), keys[i] is not null && !winners.Contains(i)))
            .ToList();
    }
}
