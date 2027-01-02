using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TraCaseSync.Core;
using TraCaseSync.Infrastructure;
using static TraCaseSync.Tests.TestHost;

namespace TraCaseSync.Tests;

public class CaseApiTests : IAsyncLifetime
{
    private readonly TestHost _host = new();
    private ApiClient Api => new(_host);

    public Task InitializeAsync() => Seed(_host);
    public Task DisposeAsync() => _host.DisposeAsync();

    private static async Task Seed(TestHost host)
    {
        await host.InitializeAsync();
        host.Records.Add(Case(name: "Dataverse Name"));
        await host.Migrate();
        host.Logics.Cases["LGX-1"] = new LogicsCaseDetail(
            "LGX-1", "Logics Name", 150, [2022, 2023], "Installment Agreement", 175, new DateOnly(2025, 3, 1));
    }

    [Fact]
    public async Task View_merges_dataverse_and_logics()
    {
        var view = (await Api.View("lgx-1")).Body;

        Assert.Equal("New", view.GetProperty("dataverse").GetProperty("status").GetString());
        Assert.Equal("Logics", view.GetProperty("logics").GetProperty("source").GetString());
        Assert.Equal(2, view.GetProperty("logics").GetProperty("taxYearsOwed").GetArrayLength());
        Assert.False(view.GetProperty("degraded").GetBoolean());
    }

    [Theory]
    [InlineData(false, "Logics Name", "Logics")]
    [InlineData(true, "Dataverse Name", "Dataverse")]
    public async Task Client_name_owner_follows_cutover(bool cutover, string name, string source)
    {
        var host = new TestHost { CutoverComplete = cutover };
        await Seed(host);
        try
        {
            var client = (await new ApiClient(host).View("LGX-1")).Body.GetProperty("client");

            Assert.Equal(name, client.GetProperty("clientFullName").GetString());
            Assert.Equal(source, client.GetProperty("source").GetString());
        }
        finally
        {
            await host.DisposeAsync();
        }
    }

    [Theory]
    [InlineData(LogicsFault.Unavailable)]
    [InlineData(LogicsFault.Timeout)]
    public async Task View_degrades_when_logics_fails(LogicsFault fault)
    {
        for (var i = 0; i < 3; i++) _host.LogicsFaults.Scripted.Enqueue(fault);

        var response = await Api.View("LGX-1");

        AssertDegraded(response);
        Assert.Equal(3, _host.LogicsFaults.Requests);
    }

    [Fact]
    public async Task View_degrades_when_logics_has_no_case()
    {
        _host.Logics.Cases.Clear();

        AssertDegraded(await Api.View("LGX-1"));
    }

    private static void AssertDegraded(Response response)
    {
        Assert.Equal(200, response.Status);
        Assert.True(response.Body.GetProperty("degraded").GetBoolean());
        Assert.Equal(JsonValueKind.Null, response.Body.GetProperty("logics").ValueKind);
        Assert.Contains("TaxYearsOwed", response.Body.GetProperty("warnings")[0].GetString());
        Assert.Equal("Dataverse Name", response.Body.GetProperty("client").GetProperty("clientFullName").GetString());
    }

    [Theory]
    [InlineData("LGX-404")]
    [InlineData("not-an-id")]
    public async Task Unknown_case_returns_404(string id) =>
        Assert.Equal(404, (await Api.View(id)).Status);

    [Fact]
    public async Task Missing_api_key_returns_401() =>
        Assert.Equal(401, (await Api.SendAsync((f, r) => f.GetCase(r, "LGX-1"), "", ("X-User-Role", "Manager"))).Status);

    [Fact]
    public async Task Preparer_cannot_assign() =>
        Assert.Equal(403, (await Api.Assign("LGX-1", 1, "Preparer")).Status);

    [Fact]
    public async Task Stale_version_returns_409() =>
        Assert.Equal(409, (await Api.Assign("LGX-1", 7)).Status);

    [Fact]
    public async Task Assign_increments_version_audits_and_evicts_both_ids()
    {
        var id = (await Api.View("LGX-1")).Body.GetProperty("crmRecordId").GetString()!;
        await Api.View(id);

        Assert.Equal(200, (await Api.Assign(id, 1)).Status);

        foreach (var key in new[] { id, "LGX-1" })
        {
            var view = (await Api.View(key)).Body;
            Assert.Equal(2, view.GetProperty("version").GetInt32());
            Assert.Equal("AG-99", view.GetProperty("dataverse").GetProperty("assignedAgentId").GetString());
        }
        Assert.Contains(await _host.Store.GetAuditEventsAsync(), e => e.Action == "Assigned");
    }

    [Fact]
    public async Task Dataverse_part_is_cached_until_an_update()
    {
        await Api.View("LGX-1");
        var reads = _host.Faults.Requests;
        await Api.View("LGX-1");
        Assert.Equal(reads, _host.Faults.Requests);

        await Api.Webhook(Case(name: "Dataverse Name", amount: "200"));

        Assert.Equal(2, (await Api.View("LGX-1")).Body.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task Activity_is_stored_and_audited()
    {
        var response = await Api.SendAsync((f, r) => f.AddActivity(r, "LGX-1"),
            """{"type":"Call","summary":"Quibble asked about a payment"}""", ApiClient.As("Preparer"));

        Assert.Equal(201, response.Status);
        await using var db = await _host.Db();
        Assert.Equal(ActivityType.Call, (await db.Activities.SingleAsync()).Type);
        var audit = Assert.Single(await _host.Store.GetAuditEventsAsync(), e => e.Action == "ActivityAdded");
        Assert.DoesNotContain("Quibble", audit.Metadata);
    }

    [Fact]
    public async Task Migration_endpoints_return_batch_and_reconciliation()
    {
        var auth = ApiClient.As("Manager");
        var started = await Api.SendAsync((f, r) => f.StartMigration(r), "", auth);
        var id = started.Body.GetProperty("batchId").GetString()!;
        Assert.Equal(202, started.Status);
        await _host.Queue.DrainAsync(_host);

        Assert.Equal(1, (await Api.SendAsync((f, r) => f.GetMigration(r, id), "", auth)).Body.GetProperty("unchanged").GetInt32());
        Assert.True((await Api.SendAsync((f, r) => f.GetReconciliation(r, id), "", auth)).Body.GetProperty("passed").GetBoolean());
        Assert.Equal(404, (await Api.SendAsync((f, r) => f.GetMigration(r, Guid.NewGuid().ToString()), "", auth)).Status);
    }

    [Fact]
    public async Task Migration_endpoints_require_the_api_key()
    {
        var id = Guid.NewGuid().ToString();

        Assert.Equal(401, (await Api.SendAsync((f, r) => f.StartMigration(r))).Status);
        Assert.Equal(401, (await Api.SendAsync((f, r) => f.GetMigration(r, id))).Status);
        Assert.Equal(401, (await Api.SendAsync((f, r) => f.GetReconciliation(r, id))).Status);
    }

    [Fact]
    public async Task Sync_keeps_dataverse_status_and_assignment()
    {
        await Api.Assign("LGX-1", 1);
        _host.Records[0] = Case(name: "Dataverse Name", amount: "200", status: "CLSD", agent: "AG-02");

        var summary = await _host.Migrate();

        Assert.Equal(1, summary.Updated);
        var record = (await _host.Target.GetByAlternateKeyAsync("LGX-1"))!;
        Assert.Equal((CaseStatus.New, "AG-99", 200m), (record.Status, record.AssignedAgentId, record.TaxDebtAmount));
        Assert.True((await _host.Get<ReconciliationService>().RunAsync(summary.BatchId)).Passed);
    }

    [Fact]
    public async Task Legacy_status_change_alone_is_unchanged()
    {
        _host.Records[0] = Case(name: "Dataverse Name", status: "CLSD");

        var summary = await _host.Migrate();

        Assert.Equal((0, 1), (summary.Updated, summary.Unchanged));
    }

    [Fact]
    public async Task After_cutover_sync_does_not_rewrite_name_or_amount()
    {
        var host = new TestHost { CutoverComplete = true };
        await Seed(host);
        try
        {
            host.Records[0] = Case(name: "Legacy Edit", amount: "999");

            var summary = await host.Migrate();

            Assert.Equal((0, 1), (summary.Updated, summary.Unchanged));
            Assert.Equal("Dataverse Name", (await host.Target.GetByAlternateKeyAsync("LGX-1"))!.ClientFullName);
            Assert.True((await host.Get<ReconciliationService>().RunAsync(summary.BatchId)).Passed);
        }
        finally
        {
            await host.DisposeAsync();
        }
    }

    [Fact]
    public async Task Unhandled_exception_returns_problem_500_with_the_callers_correlation_id()
    {
        _host.Faults.Scripted.Enqueue(System.Net.HttpStatusCode.Forbidden);

        var response = await Api.SendAsync((f, r) => f.GetCase(r, "LGX-1"), "",
            [.. ApiClient.As("Manager"), ("X-Correlation-Id", "abc-123")]);

        Assert.Equal((500, "abc-123"), (response.Status, response.CorrelationId));
    }

    [Theory]
    [InlineData("Status", false, SystemOfRecord.Dataverse)]
    [InlineData("IrsCaseType", true, SystemOfRecord.Logics)]
    [InlineData("TaxDebtAmount", false, SystemOfRecord.Logics)]
    [InlineData("TaxDebtAmount", true, SystemOfRecord.Dataverse)]
    public void Ownership_table(string field, bool cutover, SystemOfRecord owner) =>
        Assert.Equal(owner, SystemOfRecordPolicy.OwnerOf(field, cutover));
}
