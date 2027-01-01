using Microsoft.EntityFrameworkCore;
using TraCaseSync.Core;
using static TraCaseSync.Tests.TestHost;

namespace TraCaseSync.Tests;

public class MigrationTests : IAsyncLifetime
{
    private readonly TestHost _host = new();

    public Task InitializeAsync() => _host.InitializeAsync();
    public Task DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Second_run_creates_and_updates_nothing()
    {
        _host.Records.AddRange([Case("LGX-1"), Case("LGX-2"), Case("LGX-3", status: "XX")]);

        await _host.Migrate();
        var auditsAfterFirst = (await _host.Store.GetAuditEventsAsync()).Count;
        var second = await _host.Migrate();

        Assert.Equal((0, 0, 2, 1), (second.Created, second.Updated, second.Unchanged, second.Failed));
        Assert.Equal((2, 2), (auditsAfterFirst, (await _host.Store.GetAuditEventsAsync()).Count));
        Assert.Equal(2, (await _host.Target.ListAsync()).Count);
    }

    [Fact]
    public async Task Bad_record_is_recorded_and_batch_finishes()
    {
        _host.Records.AddRange([Case("LGX-1"), Case("LGX-2", amount: "abc"), Case("LGX-3")]);

        var summary = await _host.Migrate();

        Assert.Equal((2, 1), (summary.Created, summary.Failed));
        var failed = Assert.Single(await _host.Store.GetFailedAsync(summary.BatchId));
        Assert.Equal(("LGX-2", "debt amount is not a number"), (failed.CaseNumber, failed.Reasons));
        Assert.NotNull((await _host.Store.GetBatchAsync(summary.BatchId))!.FinishedUtc);
    }

    [Fact]
    public async Task Target_error_fails_only_that_record()
    {
        _host.Records.AddRange([Case("LGX-1"), Case("LGX-2")]);
        _host.Faults.Scripted.Enqueue(System.Net.HttpStatusCode.BadRequest);

        var summary = await _host.Migrate();

        Assert.Equal((1, 1), (summary.Created, summary.Failed));
        Assert.Equal("target error (HTTP 400)", Assert.Single(await _host.Store.GetFailedAsync(summary.BatchId)).Reasons);
    }

    [Fact]
    public async Task Latest_duplicate_wins()
    {
        _host.Records.AddRange(
        [
            Case("LGX-1", amount: "200", modified: "2025-05-01"),
            Case(" lgx-1 ", amount: "100", modified: "2025-01-01"),
        ]);

        var summary = await _host.Migrate();

        Assert.Equal((1, 1), (summary.Created, summary.Skipped));
        Assert.Equal(200, (await _host.Target.GetByAlternateKeyAsync("LGX-1"))!.TaxDebtAmount);
        Assert.Contains(await _host.Store.GetResultsAsync(summary.BatchId), r => r.Reason == "superseded duplicate");
    }

    [Fact]
    public async Task Newer_target_is_not_overwritten()
    {
        _host.Records.Add(Case(amount: "500", modified: "2025-06-01"));
        await _host.Migrate();
        _host.Records[0] = Case(amount: "100", modified: "2025-01-01");

        var summary = await _host.Migrate();

        Assert.Equal((0, 1), (summary.Updated, summary.Skipped));
        Assert.Equal("target is newer", Assert.Single(await _host.Store.GetResultsAsync(summary.BatchId)).Reason);
        Assert.Equal(500, (await _host.Target.GetByAlternateKeyAsync("LGX-1"))!.TaxDebtAmount);
    }

    [Fact]
    public async Task One_changed_field_gives_one_update()
    {
        _host.Records.AddRange([Case("LGX-1"), Case("LGX-2")]);
        await _host.Migrate();
        _host.Records[1] = Case("LGX-2", status: "CLSD");

        var summary = await _host.Migrate();

        Assert.Equal((0, 1, 1), (summary.Created, summary.Updated, summary.Unchanged));
        Assert.Equal(2, (await _host.Target.GetByAlternateKeyAsync("LGX-2"))!.Version);
    }

    [Fact]
    public async Task Reconciliation_passes_then_fails_after_a_target_row_is_deleted()
    {
        _host.Records.AddRange([Case("LGX-1"), Case("LGX-2"), Case("LGX-3", name: "")]);
        var summary = await _host.Migrate();
        var service = _host.Get<ReconciliationService>();

        var clean = await service.RunAsync(summary.BatchId);
        await using (var db = await _host.Db())
            await db.CrmCases.Where(c => c.LogicsCaseId == "LGX-2").ExecuteDeleteAsync();
        var broken = await service.RunAsync(summary.BatchId);

        Assert.True(clean.Passed, string.Join("; ", clean.Reasons));
        Assert.False(broken.Passed);
        Assert.Equal(["LGX-2"], broken.MissingInTarget);
    }

    [Fact]
    public async Task Audit_events_hold_no_names_or_amounts()
    {
        _host.Records.Add(Case(name: "Zelda Quibble", amount: "$98,765.43"));
        await _host.Migrate();
        _host.Records[0] = Case(name: "Wanda Vexley", amount: "$87,654.32");
        await _host.Migrate();

        var events = await _host.Store.GetAuditEventsAsync();

        Assert.Equal(["Created", "Updated"], events.Select(e => e.Action));
        var text = string.Join('|', events.Select(e => $"{e.CorrelationId} {e.Actor} {e.Action} {e.Metadata}"));
        foreach (var secret in new[] { "Zelda", "Quibble", "Wanda", "Vexley", "98765", "98,765", "87654", "87,654" })
            Assert.DoesNotContain(secret, text);
    }
}
