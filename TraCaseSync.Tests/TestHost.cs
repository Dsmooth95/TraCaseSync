using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using TraCaseSync.Core;
using TraCaseSync.Infrastructure;

namespace TraCaseSync.Tests;

public sealed class TestHost : IAsyncLifetime
{
    private readonly string _directory = Directory.CreateTempSubdirectory("tracasesync").FullName;
    private ServiceProvider _provider = null!;

    public const string ApiKey = "test-api-key";
    public const string Secret = "test-webhook-secret";

    public bool CutoverComplete { get; init; }
    public string? WebhookSecret { get; init; } = Secret;
    public string? PreviousWebhookSecret { get; init; }
    public FakePublisher Queue => Get<FakePublisher>();
    public List<LegacyCase> Records { get; } = [];
    public MockLogicsData Logics => Get<MockLogicsData>();
    public MockLogicsFaultInjector LogicsFaults => Get<MockLogicsFaultInjector>();
    public MockFaultInjector Faults => Get<MockFaultInjector>();
    public IDataverseClient Target => Get<IDataverseClient>();
    public IMigrationStore Store => Get<IMigrationStore>();

    public T Get<T>() where T : notnull => _provider.GetRequiredService<T>();

    public async Task InitializeAsync()
    {
        var source = Substitute.For<ILegacyCaseSource>();
        source.ReadAllAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<LegacyCase>>(Records.ToList()));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTraCaseSync(new TraCaseSyncOptions(Path.Combine(_directory, "test.db"), "unused", _directory)
        {
            BaseDelay = TimeSpan.FromMilliseconds(5),
            LogicsDetailPath = "unused",
            LogicsAttemptTimeout = TimeSpan.FromMilliseconds(200),
            CutoverComplete = CutoverComplete,
            ApiKey = ApiKey,
            WebhookSecret = WebhookSecret,
            PreviousWebhookSecret = PreviousWebhookSecret,
        });
        services.AddSingleton(source);
        services.AddSingleton<FakePublisher>();
        services.AddSingleton<ICaseEventPublisher>(sp => sp.GetRequiredService<FakePublisher>());
        _provider = services.BuildServiceProvider();

        await using var db = await Db();
        await db.Database.MigrateAsync();
    }

    public Task<AppDbContext> Db() => Get<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

    public Task<MigrationSummary> Migrate() => Get<MigrationService>().RunAsync(Guid.NewGuid().ToString("N"));

    public static LegacyCase Case(
        string number = "LGX-1", string name = "Test Person", string amount = "100",
        string status = "OPEN", string agent = "AG-01", string modified = "2025-01-01T00:00:00Z") =>
        new(number, name, amount, status, agent, modified);

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }
}
