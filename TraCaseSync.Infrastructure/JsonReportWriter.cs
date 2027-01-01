using System.Text.Json;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

public sealed class JsonReportWriter(string directory) : IReconciliationReportWriter
{
    public async Task<string> WriteAsync(ReconciliationReport report, CancellationToken ct = default)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"reconciliation_{report.BatchId}.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), ct);
        return path;
    }
}
