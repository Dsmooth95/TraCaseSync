using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

/// <summary>Client for the MOCK Dataverse API. Retries are applied by the HttpClient pipeline.</summary>
public sealed class MockDataverseClient(HttpClient http, DataverseCaseCache cache) : IDataverseClient
{
    public async Task<UpsertResult> UpsertByAlternateKeyAsync(CrmCaseDto dto, CancellationToken ct = default)
    {
        using var response = await http.PatchAsJsonAsync(KeyPath(dto.LogicsCaseId), dto, ct);
        cache.Evict(dto.LogicsCaseId);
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

    public async Task<CrmCase?> GetByIdAsync(Guid crmRecordId, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"tra_cases({crmRecordId})", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CrmCase>(ct);
    }

    public async Task<bool> AssignAsync(CrmCase current, string agentId, int expectedVersion, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"tra_cases({current.CrmRecordId})")
        {
            Content = JsonContent.Create(new AssignPatch(agentId)),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{expectedVersion}\"", isWeak: true));
        using var response = await http.SendAsync(request, ct);
        cache.Evict(current.LogicsCaseId);
        cache.Evict(current.CrmRecordId.ToString());
        if (response.StatusCode == HttpStatusCode.PreconditionFailed) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    public async Task AddActivityAsync(Activity activity, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("tra_activities", activity, ct);
        response.EnsureSuccessStatusCode();
    }

    private static string KeyPath(string id) => $"tra_cases(tra_logicscaseid='{id}')";
}
