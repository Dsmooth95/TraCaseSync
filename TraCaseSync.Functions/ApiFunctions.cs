using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using TraCaseSync.Core;

namespace TraCaseSync.Functions;

// Routes are under /api/v1 (see host.json). Authorization is checked in Core, not by the Functions host.
public sealed class ApiFunctions(WebhookService webhooks, BatchService batches, CaseCommandService cases)
{
    [Function("CaseUpdatesWebhook")]
    public async Task<IActionResult> CaseUpdates(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "webhooks/case-updates")] HttpRequest req) =>
        Result(await webhooks.HandleAsync(
            await Body(req), Header(req, "X-Webhook-Signature"), Header(req, "X-Webhook-Timestamp"),
            Header(req, "Idempotency-Key"), Correlation(req), req.HttpContext.RequestAborted));

    [Function("StartMigration")]
    public async Task<IActionResult> StartMigration(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "migrations")] HttpRequest req) =>
        Result(await batches.StartAsync(Header(req, "X-Api-Key"), Header(req, "X-User-Role"), Correlation(req), req.HttpContext.RequestAborted));

    [Function("GetMigration")]
    public async Task<IActionResult> GetMigration(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "migrations/{batchId}")] HttpRequest req, string batchId) =>
        Result(await batches.GetAsync(batchId, Header(req, "X-Api-Key"), Header(req, "X-User-Role"), Correlation(req), req.HttpContext.RequestAborted));

    [Function("GetReconciliation")]
    public async Task<IActionResult> GetReconciliation(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "migrations/{batchId}/reconciliation")] HttpRequest req, string batchId) =>
        Result(await batches.ReconcileAsync(batchId, Header(req, "X-Api-Key"), Header(req, "X-User-Role"), Correlation(req), req.HttpContext.RequestAborted));

    [Function("GetCase")]
    public async Task<IActionResult> GetCase(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "cases/{idOrLegacyId}")] HttpRequest req, string idOrLegacyId) =>
        Result(await cases.GetViewAsync(
            idOrLegacyId, Header(req, "X-Api-Key"), Header(req, "X-User-Role"), Correlation(req), req.HttpContext.RequestAborted));

    [Function("AddActivity")]
    public async Task<IActionResult> AddActivity(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "cases/{id}/activities")] HttpRequest req, string id) =>
        Result(await cases.AddActivityAsync(
            id, await Body(req), Header(req, "X-Api-Key"), Header(req, "X-User-Role"), Correlation(req), req.HttpContext.RequestAborted));

    [Function("AssignCase")]
    public async Task<IActionResult> AssignCase(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "cases/{id}/assign")] HttpRequest req, string id) =>
        Result(await cases.AssignAsync(
            id, await Body(req), Header(req, "X-Api-Key"), Header(req, "X-User-Role"), Correlation(req), req.HttpContext.RequestAborted));

    private static string? Header(HttpRequest req, string name) =>
        req.Headers.TryGetValue(name, out var value) ? value.ToString() : null;

    private static string Correlation(HttpRequest req) => CorrelationIdMiddleware.Get(req.HttpContext);

    private static async Task<byte[]> Body(HttpRequest req)
    {
        using var buffer = new MemoryStream();
        await req.Body.CopyToAsync(buffer, req.HttpContext.RequestAborted);
        return buffer.ToArray();
    }

    private static ContentResult Result(ApiResult result) => new()
    {
        StatusCode = result.Status,
        Content = result.Json,
        ContentType = result.Status >= 400 ? "application/problem+json" : "application/json",
    };
}
