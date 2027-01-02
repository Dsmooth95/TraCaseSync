using Microsoft.Azure.Functions.Worker;
using TraCaseSync.Core;

namespace TraCaseSync.Functions;

public sealed class QueueFunctions(MigrationQueueService migrations, NotificationService notifications)
{
    [Function("MigrationWorker")]
    public Task MigrationWorker(
        [QueueTrigger(QueueNames.Batches, Connection = "AzureWebJobsStorage")] string message, CancellationToken ct) =>
        migrations.HandleAsync(message, ct);

    [Function("NotificationWorker")]
    public Task NotificationWorker(
        [QueueTrigger(QueueNames.Notifications, Connection = "AzureWebJobsStorage")] string message, CancellationToken ct) =>
        notifications.HandleAsync(message, ct);
}
