using Microsoft.EntityFrameworkCore;
using TraCaseSync.Core;
using static TraCaseSync.Tests.TestHost;

namespace TraCaseSync.Tests;

public class WebhookTests : IAsyncLifetime
{
    private readonly TestHost _host = new();
    private ApiClient Api => new(_host);

    public Task InitializeAsync() => _host.InitializeAsync();
    public Task DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Bad_signature_returns_401() =>
        Assert.Equal(401, (await Api.Webhook(Case(), secret: "wrong")).Status);

    [Fact]
    public async Task Old_timestamp_returns_401() =>
        Assert.Equal(401, (await Api.Webhook(Case(), age: TimeSpan.FromMinutes(6))).Status);

    [Fact]
    public async Task Missing_secret_fails_closed()
    {
        var host = new TestHost { WebhookSecret = null };
        await host.InitializeAsync();
        try
        {
            Assert.Equal(401, (await new ApiClient(host).Webhook(Case(), secret: "")).Status);
        }
        finally
        {
            await host.DisposeAsync();
        }
    }

    [Fact]
    public async Task Missing_idempotency_key_returns_400() =>
        Assert.Equal(400, (await Api.Webhook(Case(), key: null)).Status);

    [Fact]
    public async Task Invalid_record_returns_400() =>
        Assert.Equal(400, (await Api.Webhook(Case(amount: "abc"))).Status);

    [Fact]
    public async Task Creates_then_updates_then_reports_unchanged()
    {
        var created = await Api.Webhook(Case(), "a");
        var updated = await Api.Webhook(Case(amount: "200"), "b");
        var unchanged = await Api.Webhook(Case(amount: "200"), "c");

        Assert.Equal((201, 200, 200), (created.Status, updated.Status, unchanged.Status));
        Assert.Equal("Updated", updated.Body.GetProperty("outcome").GetString());
        Assert.Equal("Unchanged", unchanged.Body.GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task Replay_returns_the_first_response()
    {
        var first = await Api.Webhook(Case());
        var replay = await Api.Webhook(Case());

        Assert.Equal((first.Status, first.Text), (replay.Status, replay.Text));
        Assert.Equal(1, _host.Faults.Writes);
    }

    [Fact]
    public async Task Same_key_with_different_body_returns_422()
    {
        await Api.Webhook(Case());

        Assert.Equal(422, (await Api.Webhook(Case(amount: "200"))).Status);
    }

    [Fact]
    public async Task Simultaneous_requests_with_one_key_write_once()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => Api.Webhook(Case()))));

        Assert.Contains(responses, r => r.Status == 201);
        Assert.All(responses, r => Assert.Contains(r.Status, new[] { 201, 409 }));
        Assert.Equal(1, _host.Faults.Writes);
    }

    [Fact]
    public async Task Failed_attempt_returns_500_and_frees_the_key()
    {
        _host.Faults.Scripted.Enqueue(System.Net.HttpStatusCode.BadRequest);

        var failed = await Api.Webhook(Case());
        var retried = await Api.Webhook(Case());

        Assert.Equal((500, 201), (failed.Status, retried.Status));
        await using var db = await _host.Db();
        Assert.Equal(1, await db.IdempotencyRecords.CountAsync());
    }
}
