using System.Diagnostics;
using System.Net;
using TraCaseSync.Core;

namespace TraCaseSync.Tests;

public class RetryTests : IAsyncLifetime
{
    private readonly TestHost _host = new();
    private readonly CrmCaseDto _dto = ((MapResult.Success)CaseMapper.Map(TestHost.Case())).Case;

    public Task InitializeAsync() => _host.InitializeAsync();
    public Task DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Retries_429_after_retry_after_and_writes_once()
    {
        _host.Faults.Scripted.Enqueue(HttpStatusCode.TooManyRequests);
        _host.Faults.Scripted.Enqueue(HttpStatusCode.TooManyRequests);
        var timer = Stopwatch.StartNew();

        var result = await _host.Target.UpsertByAlternateKeyAsync(_dto);

        Assert.Equal(UpsertResult.Created, result);
        Assert.True(timer.Elapsed >= TimeSpan.FromSeconds(1.9), $"elapsed {timer.Elapsed}");
        Assert.Equal((3, 1), (_host.Faults.Requests, _host.Faults.Writes));
        Assert.Equal(1, Assert.Single(await _host.Target.ListAsync()).Version);
    }

    [Fact]
    public async Task Retries_503()
    {
        _host.Faults.Scripted.Enqueue(HttpStatusCode.ServiceUnavailable);

        await _host.Target.UpsertByAlternateKeyAsync(_dto);

        Assert.Equal((2, 1), (_host.Faults.Requests, _host.Faults.Writes));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Does_not_retry_other_4xx(HttpStatusCode status)
    {
        _host.Faults.Scripted.Enqueue(status);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => _host.Target.UpsertByAlternateKeyAsync(_dto));

        Assert.Equal(status, error.StatusCode);
        Assert.Equal((1, 0), (_host.Faults.Requests, _host.Faults.Writes));
    }
}
