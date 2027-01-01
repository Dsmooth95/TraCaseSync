using System.Net;
using System.Net.Http.Json;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

/// <summary>Client for the MOCK Dataverse API. Retries are applied by the HttpClient pipeline.</summary>
public sealed class MockDataverseClient(HttpClient http) : IDataverseClient
{
    public async Task<UpsertResult> UpsertByAlternateKeyAsync(CrmCaseDto dto, CancellationToken ct = default)
    {
        using var response = await http.PatchAsJsonAsync(KeyPath(dto.LogicsCaseId), dto, ct);
        response.EnsureSuccessStatusCode();
        return response.StatusCode == HttpStatusCode.Created ? UpsertResult.Created : UpsertResult.Updated;
    }

    public async Task<CrmCase?> GetByAlternateKeyAsync(string logicsCaseId, CancellationToken ct = default)
    {
        using var response = await http.GetAsync(KeyPath(logicsCaseId), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CrmCase>(ct);
    }

    public async Task<IReadOnlyList<CrmCase>> ListAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<CrmCase>>("tra_cases", ct) ?? [];

    private static string KeyPath(string id) => $"tra_cases(tra_logicscaseid='{id}')";
}
