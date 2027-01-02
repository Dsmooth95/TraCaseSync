using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TraCaseSync.Functions;
using TraCaseSync.Infrastructure;

var builder = FunctionsApplication.CreateBuilder(args);
builder.ConfigureFunctionsWebApplication();
builder.UseMiddleware<CorrelationIdMiddleware>();
builder.UseMiddleware<GlobalExceptionMiddleware>();

var config = builder.Configuration;
string Setting(string name, params string[] fallback) =>
    config[name] is { Length: > 0 } value ? value : Path.Combine([AppContext.BaseDirectory, .. fallback]);

// Runtime files stay out of the app folder: the Functions host reloads when that folder changes.
var runtime = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TraCaseSync");
Directory.CreateDirectory(runtime);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);

builder.Services.AddTraCaseSync(new TraCaseSyncOptions(
    config["DatabasePath"] is { Length: > 0 } database ? database : Path.Combine(runtime, "tracase.db"),
    Setting("LegacyDataPath", "data", "legacy_cases.json"),
    config["ReportsDirectory"] is { Length: > 0 } reports ? reports : Path.Combine(runtime, "reports"))
{
    LogicsDetailPath = Setting("LogicsDetailPath", "data", "logics_case_detail.json"),
    CutoverComplete = config.GetValue<bool>("CutoverComplete"),
    ApiKey = config["ApiKey"],
    WebhookSecret = config["WebhookSecret"],
    PreviousWebhookSecret = config["WebhookSecretPrevious"],
    QueueConnectionString = config["AzureWebJobsStorage"] is { Length: > 0 } storage ? storage : "UseDevelopmentStorage=true",
});

var host = builder.Build();
await using (var db = await host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
    await db.Database.MigrateAsync();
await host.RunAsync();
