using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

public enum LogicsFault { Unavailable, Timeout }

public sealed class MockLogicsData
{
    public ConcurrentDictionary<string, LogicsCaseDetail> Cases { get; } = new();

    public MockLogicsData(string path)
    {
        if (!File.Exists(path)) return;
        var details = JsonSerializer.Deserialize<List<LogicsCaseDetail>>(File.ReadAllText(path), ApiResult.JsonOptions) ?? [];
        foreach (var detail in details) Cases[detail.LogicsCaseId] = detail;
    }
}

public sealed class MockLogicsFaultInjector
{
    private int _requests;

    public double UnavailableRate { get; set; }
    public double TimeoutRate { get; set; }
    public ConcurrentQueue<LogicsFault> Scripted { get; } = new();
    public int Requests => _requests;

    internal LogicsFault? NextFault()
    {
        Interlocked.Increment(ref _requests);
        if (Scripted.TryDequeue(out var scripted)) return scripted;
        var roll = Random.Shared.NextDouble();
        if (roll < UnavailableRate) return LogicsFault.Unavailable;
        return roll < UnavailableRate + TimeoutRate ? LogicsFault.Timeout : null;
    }
}

/// <summary>MOCK of a legacy case detail API. Nothing leaves the process.</summary>
public sealed class MockLogicsHandler(MockLogicsData data, MockLogicsFaultInjector faults) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        switch (faults.NextFault())
        {
            case LogicsFault.Unavailable:
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            case LogicsFault.Timeout:
                await Task.Delay(Timeout.Infinite, ct);
                break;
        }

        var id = request.RequestUri!.Segments[^1];
        return data.Cases.TryGetValue(id, out var detail)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(detail) }
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}

/// <summary>Client for the MOCK Logics API.</summary>
public sealed class MockLogicsCaseClient(HttpClient http) : ILogicsCaseClient
{
    public async Task<LogicsCaseDetail?> GetCaseDetailAsync(string logicsCaseId, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"cases/{logicsCaseId}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<LogicsCaseDetail>(ct);
    }
}
