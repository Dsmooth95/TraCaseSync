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

    private static bool IsTransient(Outcome<HttpResponseMessage> outcome) =>
        outcome.Exception is TimeoutRejectedException
        || outcome.Result?.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable;
}
