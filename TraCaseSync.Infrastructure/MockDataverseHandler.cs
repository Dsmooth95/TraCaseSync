using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

public sealed class MockFaultInjector
{
    private int _requests;
    private int _writes;

    public double ThrottleRate { get; set; }
    public double UnavailableRate { get; set; }
    public TimeSpan RetryAfter { get; set; } = TimeSpan.FromSeconds(1);
    /// <summary>Statuses returned by the next calls, in order, before the random rates apply.</summary>
    public ConcurrentQueue<HttpStatusCode> Scripted { get; } = new();
    public int Requests => _requests;
    public int Writes => _writes;

    internal void CountWrite() => Interlocked.Increment(ref _writes);

    internal HttpResponseMessage? NextFault()
    {
        Interlocked.Increment(ref _requests);
        HttpStatusCode status;
        if (!Scripted.TryDequeue(out status))
        {
            var roll = Random.Shared.NextDouble();
            if (roll < ThrottleRate) status = HttpStatusCode.TooManyRequests;
            else if (roll < ThrottleRate + UnavailableRate) status = HttpStatusCode.ServiceUnavailable;
            else return null;
        }

        var response = new HttpResponseMessage(status);
        if (status == HttpStatusCode.TooManyRequests)
            response.Headers.RetryAfter = new RetryConditionHeaderValue(RetryAfter);
        return response;
    }
}

/// <summary>MOCK of a small part of the Dataverse Web API, stored in SQLite. Nothing leaves the process.</summary>
public sealed partial class MockDataverseHandler(
    IDbContextFactory<AppDbContext> factory, MockFaultInjector faults, TimeProvider clock) : HttpMessageHandler
{
    [GeneratedRegex(@"/tra_cases\(tra_logicscaseid='(LGX-[0-9]+)'\)$")]
    private static partial Regex KeyPattern();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (faults.NextFault() is { } fault) return fault;

        var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
        var key = KeyPattern().Match(path);
        await using var db = await factory.CreateDbContextAsync(ct);

        if (request.Method == HttpMethod.Get && path.EndsWith("/tra_cases"))
            return Json(await db.CrmCases.AsNoTracking().ToListAsync(ct));

        if (!key.Success) return new HttpResponseMessage(HttpStatusCode.BadRequest);
        var id = key.Groups[1].Value;
        var existing = await db.CrmCases.SingleOrDefaultAsync(c => c.LogicsCaseId == id, ct);

        if (request.Method == HttpMethod.Get)
            return existing is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : Json(existing);

        if (request.Method != HttpMethod.Patch) return new HttpResponseMessage(HttpStatusCode.MethodNotAllowed);

        var dto = await request.Content!.ReadFromJsonAsync<CrmCaseDto>(ct);
        if (dto is null || dto.LogicsCaseId != id || string.IsNullOrWhiteSpace(dto.ClientFullName) || dto.TaxDebtAmount <= 0)
            return new HttpResponseMessage(HttpStatusCode.BadRequest);

        var now = clock.GetUtcNow().UtcDateTime;
        var created = existing is null;
        var row = existing ?? new CrmCase
        {
            CrmRecordId = Guid.NewGuid(), LogicsCaseId = id, ClientFullName = "", ContentHash = "", CreatedAtUtc = now,
        };
        row.ClientFullName = dto.ClientFullName;
        row.TaxDebtAmount = dto.TaxDebtAmount;
        row.Status = dto.Status;
        row.AssignedAgentId = dto.AssignedAgentId;
        row.SourceLastModifiedUtc = dto.SourceLastModifiedUtc;
        row.ContentHash = dto.ContentHash;
        row.UpdatedAtUtc = now;
        row.Version++;
        if (created) db.Add(row);
        await db.SaveChangesAsync(ct);
        faults.CountWrite();
        return new HttpResponseMessage(created ? HttpStatusCode.Created : HttpStatusCode.NoContent);
    }

    private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
}
