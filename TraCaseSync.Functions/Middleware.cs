using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Logging;
using TraCaseSync.Core;

namespace TraCaseSync.Functions;

public sealed partial class CorrelationIdMiddleware(ILogger<CorrelationIdMiddleware> logger) : IFunctionsWorkerMiddleware
{
    public const string Header = "X-Correlation-Id";

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex Allowed();

    public Task Invoke(FunctionContext context, FunctionExecutionDelegate next) =>
        context.GetHttpContext() is { } http ? InvokeAsync(http, () => next(context)) : next(context);

    public async Task InvokeAsync(HttpContext http, Func<Task> next)
    {
        var incoming = http.Request.Headers[Header].ToString();
        var id = Allowed().IsMatch(incoming) ? incoming : Guid.NewGuid().ToString("N");
        http.Items[Header] = id;
        http.Response.Headers[Header] = id;
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id });
        await next();
    }

    public static string Get(HttpContext http) => (string)http.Items[Header]!;
}

public sealed class GlobalExceptionMiddleware(ILogger<GlobalExceptionMiddleware> logger) : IFunctionsWorkerMiddleware
{
    public Task Invoke(FunctionContext context, FunctionExecutionDelegate next) =>
        context.GetHttpContext() is { } http ? InvokeAsync(http, () => next(context)) : next(context);

    public async Task InvokeAsync(HttpContext http, Func<Task> next)
    {
        try
        {
            await next();
        }
        catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
        {
            var id = CorrelationIdMiddleware.Get(http);
            // The message is left out because it can carry record data.
            logger.LogError("Unhandled {Error}, correlation {CorrelationId}\n{Stack}", ex.GetType().Name, id, ex.StackTrace);
            var problem = ApiResult.Problem(500, "An unexpected error occurred", id);
            http.Response.StatusCode = problem.Status;
            http.Response.ContentType = "application/problem+json";
            await http.Response.WriteAsync(problem.Json);
        }
    }
}
