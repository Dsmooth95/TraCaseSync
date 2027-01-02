using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Timeout;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

public sealed record TraCaseSyncOptions(string DatabasePath, string LegacyDataPath, string ReportsDirectory)
{
    public int MaxRetries { get; init; } = 5;
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromMilliseconds(200);
    public TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public string LogicsDetailPath { get; init; } = Path.Combine("data", "logics_case_detail.json");
    public TimeSpan LogicsAttemptTimeout { get; init; } = TimeSpan.FromSeconds(2);
    public bool CutoverComplete { get; init; }
    public string? ApiKey { get; init; }
    public string? WebhookSecret { get; init; }
    public string? PreviousWebhookSecret { get; init; }
    public string QueueConnectionString { get; init; } = "UseDevelopmentStorage=true";
}

public static class ServiceRegistration
{
    public static IServiceCollection AddTraCaseSync(this IServiceCollection services, TraCaseSyncOptions options)
    {
        services.AddDbContextFactory<AppDbContext>(o => o.UseSqlite($"Data Source={options.DatabasePath};Pooling=False"));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<MockFaultInjector>();
        services.AddTransient<MockDataverseHandler>();
        services.AddSingleton<ILegacyCaseSource>(new MockLogicsSource(options.LegacyDataPath));
        services.AddSingleton<IReconciliationReportWriter>(new JsonReportWriter(options.ReportsDirectory));
        services.AddSingleton<IMigrationStore, EfMigrationStore>();
        services.AddTransient<MigrationService>();
        services.AddTransient<ReconciliationService>();
        services.AddTransient<CaseSynchronizer>();
        services.AddTransient<CaseViewService>();
        services.AddTransient<CaseCommandService>();
        services.AddTransient<WebhookService>();
        services.AddTransient<BatchService>();
        services.AddMemoryCache();
        services.AddSingleton<DataverseCaseCache>();
        services.AddSingleton(new SystemOfRecordOptions(options.CutoverComplete));
        services.AddSingleton(new ApiSecurityOptions(options.ApiKey, options.WebhookSecret, options.PreviousWebhookSecret));
        services.AddSingleton<ICaseEventPublisher>(new AzureQueueCaseEventPublisher(options.QueueConnectionString));
        services.AddSingleton<MockNotifier>();
        services.AddSingleton<INotifier>(sp => new RetryingNotifier(sp.GetRequiredService<MockNotifier>(), options.BaseDelay));
        services.AddTransient<MigrationQueueService>();
        services.AddTransient<NotificationService>();
        services.AddSingleton<AccessPolicy>();
        services.AddSingleton<IIdempotencyStore, EfIdempotencyStore>();
        AddLogics(services, options);

        services.AddHttpClient<IDataverseClient, MockDataverseClient>(c => c.BaseAddress = new Uri("https://mock-dataverse.invalid/api/data/v9.2/"))
            .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<MockDataverseHandler>())
            .AddResilienceHandler("dataverse", pipeline => pipeline
                .AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = options.MaxRetries,
                    Delay = options.BaseDelay,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    ShouldRetryAfterHeader = true,
                    ShouldHandle = args => ValueTask.FromResult(IsTransient(args.Outcome)),
                })
                .AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                {
                    FailureRatio = 0.5,
                    MinimumThroughput = 20,
                    SamplingDuration = TimeSpan.FromSeconds(30),
                    BreakDuration = TimeSpan.FromSeconds(5),
                    ShouldHandle = args => ValueTask.FromResult(IsTransient(args.Outcome)),
                })
                .AddTimeout(options.AttemptTimeout));
        return services;
    }

    private static void AddLogics(IServiceCollection services, TraCaseSyncOptions options)
    {
        services.AddSingleton(new MockLogicsData(options.LogicsDetailPath));
        services.AddSingleton<MockLogicsFaultInjector>();
        services.AddTransient<MockLogicsHandler>();
        services.AddHttpClient<ILogicsCaseClient, MockLogicsCaseClient>(c => c.BaseAddress = new Uri("https://mock-logics.invalid/api/"))
            .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<MockLogicsHandler>())
            .AddResilienceHandler("logics", pipeline => pipeline
                .AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = 2,
                    Delay = options.BaseDelay,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    ShouldHandle = args => ValueTask.FromResult(IsTransient(args.Outcome)),
                })
                .AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                {
                    FailureRatio = 0.5,
                    MinimumThroughput = 20,
                    SamplingDuration = TimeSpan.FromSeconds(30),
                    BreakDuration = TimeSpan.FromSeconds(5),
                    ShouldHandle = args => ValueTask.FromResult(IsTransient(args.Outcome)),
                })
                .AddTimeout(options.LogicsAttemptTimeout));
    }

    private static bool IsTransient(Outcome<HttpResponseMessage> outcome) =>
        outcome.Exception is TimeoutRejectedException
        || outcome.Result?.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable;
}
