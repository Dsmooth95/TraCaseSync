using System.Text.Json;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

public sealed class MockLogicsSource(string path) : ILegacyCaseSource
{
    public async Task<IReadOnlyList<LegacyCase>> ReadAllAsync(CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<LegacyCase>>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web), ct) ?? [];
    }
}
