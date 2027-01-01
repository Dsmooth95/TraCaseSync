using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TraCaseSync.Core;
using TraCaseSync.Infrastructure;

const string Database = "tracase.db";
const string Usage = "Usage: migrate | reconcile <batchId> | failed | reset";

var command = args.FirstOrDefault();
if (command == "reset")
{
    var existed = File.Exists(Database);
    File.Delete(Database);
    Console.WriteLine(existed ? $"Deleted {Database}." : $"Nothing to delete: {Database} does not exist.");
    return 0;
}
if (command is not ("migrate" or "reconcile" or "failed"))
{
    Console.WriteLine(Usage);
    return 1;
}

var batchId = Guid.Empty;
if (command == "reconcile" && (args.Length < 2 || !Guid.TryParse(args[1], out batchId)))
{
    Console.WriteLine(Usage);
    return 1;
}

var services = new ServiceCollection();
services.AddLogging(b => b.AddSimpleConsole(o => o.IncludeScopes = true).SetMinimumLevel(LogLevel.Warning));
services.AddTraCaseSync(new TraCaseSyncOptions(Database, Path.Combine("data", "legacy_cases.json"), "reports"));
await using var provider = services.BuildServiceProvider();

var faults = provider.GetRequiredService<MockFaultInjector>();
faults.ThrottleRate = Rate("MOCK_429_RATE");
faults.UnavailableRate = Rate("MOCK_503_RATE");

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
var ct = cancel.Token;

await using (var db = await provider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(ct))
    await db.Database.MigrateAsync(ct);

var store = provider.GetRequiredService<IMigrationStore>();

if (command == "migrate")
{
    var s = await provider.GetRequiredService<MigrationService>().RunAsync(Guid.NewGuid().ToString("N"), ct);
    Table(["Outcome", "Count"],
    [
        ["Created", $"{s.Created}"], ["Updated", $"{s.Updated}"], ["Unchanged", $"{s.Unchanged}"],
        ["Skipped", $"{s.Skipped}"], ["Failed", $"{s.Failed}"],
    ]);
    Console.WriteLine($"Processed {s.Total} records. Batch {s.BatchId}, correlation {s.CorrelationId}.");
    return 0;
}

if (command == "failed")
{
    var batch = await store.GetLatestBatchAsync(ct);
    if (batch is null)
    {
        Console.WriteLine("No migration has run yet.");
        return 0;
    }
    var failed = await store.GetFailedAsync(batch.BatchId, ct);
    Table(["Case number", "Reasons"], failed.Select(f => new[] { f.CaseNumber, f.Reasons }).ToList());
    Console.WriteLine($"{failed.Count} failed record(s) in latest batch {batch.BatchId}.");
    return 0;
}

if (await store.GetBatchAsync(batchId, ct) is null)
{
    Console.WriteLine($"Batch {batchId} not found.");
    return 1;
}
var report = await provider.GetRequiredService<ReconciliationService>().RunAsync(batchId, ct);
var c = report.Counts;
Table(["Measure", "Count"],
[
    ["Source records", $"{c.SourceRecords}"], ["Expected in target", $"{c.ExpectedInTarget}"], ["Actually in target", $"{c.ActuallyInTarget}"],
    ["Created", $"{c.Created}"], ["Updated", $"{c.Updated}"], ["Unchanged", $"{c.Unchanged}"], ["Skipped", $"{c.Skipped}"], ["Failed", $"{c.Failed}"],
    ["Missing in target", $"{report.MissingInTarget.Count}"], ["Not in source", $"{report.NotInSource.Count}"], ["Field mismatches", $"{report.Mismatches.Count}"],
]);
var problems = report.MissingInTarget.Select(id => new[] { id, "missing in target" })
    .Concat(report.NotInSource.Select(id => new[] { id, "not in source" }))
    .Concat(report.Mismatches.Select(m => new[] { m.CaseNumber, $"mismatch: {m.Field}" }))
    .ToList();
if (problems.Count > 0) Table(["Case number", "Problem"], problems);
Console.WriteLine(report.Passed
    ? $"PASS: batch {batchId} reconciles. Report written to reports/reconciliation_{batchId}.json."
    : $"FAIL: {string.Join("; ", report.Reasons)}. Report written to reports/reconciliation_{batchId}.json.");
return report.Passed ? 0 : 2;

static double Rate(string name) =>
    double.TryParse(Environment.GetEnvironmentVariable(name), CultureInfo.InvariantCulture, out var value) ? value : 0;

static void Table(string[] headers, IReadOnlyList<string[]> rows)
{
    var widths = headers.Select((h, i) => rows.Select(r => r[i].Length).Append(h.Length).Max()).ToArray();
    string Line(string[] cells) => string.Join("  ", cells.Select((cell, i) => cell.PadRight(widths[i]))).TrimEnd();
    Console.WriteLine(Line(headers));
    Console.WriteLine(Line(widths.Select(w => new string('-', w)).ToArray()));
    foreach (var row in rows) Console.WriteLine(Line(row));
}
