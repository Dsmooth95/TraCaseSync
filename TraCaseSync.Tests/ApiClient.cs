using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TraCaseSync.Core;
using TraCaseSync.Functions;

namespace TraCaseSync.Tests;

public sealed record Response(int Status, string Text, string CorrelationId)
{
    public JsonElement Body => JsonDocument.Parse(Text).RootElement;
}

/// <summary>Calls the functions through both middlewares, without the Functions host.</summary>
public sealed class ApiClient(TestHost host)
{
    private ApiFunctions Functions => ActivatorUtilities.CreateInstance<ApiFunctions>(host.Get<IServiceProvider>());

    public async Task<Response> SendAsync(
        Func<ApiFunctions, HttpRequest, Task<IActionResult>> call, string body = "", params (string Name, string Value)[] headers)
    {
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        http.Response.Body = new MemoryStream();
        foreach (var (name, value) in headers) http.Request.Headers[name] = value;

        ContentResult? result = null;
        var correlation = new CorrelationIdMiddleware(NullLogger<CorrelationIdMiddleware>.Instance);
        var errors = new GlobalExceptionMiddleware(NullLogger<GlobalExceptionMiddleware>.Instance);
        await correlation.InvokeAsync(http, () => errors.InvokeAsync(http,
            async () => result = (ContentResult)await call(Functions, http.Request)));

        var response = new Response(
            result?.StatusCode ?? http.Response.StatusCode,
            result?.Content ?? Encoding.UTF8.GetString(((MemoryStream)http.Response.Body).ToArray()),
            http.Response.Headers[CorrelationIdMiddleware.Header].ToString());

        if (response.Status >= 400)
        {
            Assert.Equal(response.Status, response.Body.GetProperty("status").GetInt32());
            Assert.Equal(response.CorrelationId, response.Body.GetProperty("correlationId").GetString());
            Assert.NotEmpty(response.Body.GetProperty("title").GetString()!);
        }
        return response;
    }

    public Task<Response> Webhook(
        LegacyCase record, string? key = "key-1", string secret = TestHost.Secret, TimeSpan age = default)
    {
        var body = JsonSerializer.Serialize(record, ApiResult.JsonOptions);
        var timestamp = DateTimeOffset.UtcNow.Subtract(age).ToUnixTimeSeconds().ToString();
        var headers = new List<(string, string)>
        {
            ("X-Webhook-Timestamp", timestamp),
            ("X-Webhook-Signature", WebhookSignature.Compute(secret, timestamp, Encoding.UTF8.GetBytes(body))),
        };
        if (key is not null) headers.Add(("Idempotency-Key", key));
        return SendAsync((f, r) => f.CaseUpdates(r), body, [.. headers]);
    }

    public static (string, string)[] As(string role) => [("X-Api-Key", TestHost.ApiKey), ("X-User-Role", role)];

    public Task<Response> View(string id, string role = "Preparer") =>
        SendAsync((f, r) => f.GetCase(r, id), "", As(role));

    public Task<Response> Assign(string id, int expectedVersion, string role = "Manager") =>
        SendAsync((f, r) => f.AssignCase(r, id), $$"""{"agentId":"AG-99","expectedVersion":{{expectedVersion}}}""", As(role));
}
