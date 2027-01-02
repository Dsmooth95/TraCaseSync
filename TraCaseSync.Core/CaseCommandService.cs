using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TraCaseSync.Core;

public sealed record ApiSecurityOptions(string? ApiKey, string? WebhookSecret, string? PreviousWebhookSecret = null);

/// <summary>DEMO stand-in for Entra ID: a shared API key plus a role the caller states itself.</summary>
public sealed class AccessPolicy(ApiSecurityOptions options)
{
    public const string Manager = "Manager";

    public ApiResult? Check(string? apiKey, string? role, string correlationId)
    {
        if (string.IsNullOrEmpty(options.ApiKey) || apiKey is null
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(apiKey), Encoding.UTF8.GetBytes(options.ApiKey)))
            return ApiResult.Problem(401, "Missing or invalid API key", correlationId);
        return string.IsNullOrWhiteSpace(role) ? ApiResult.Problem(401, "Missing user role", correlationId) : null;
    }
}

public sealed class CaseCommandService(
    AccessPolicy access,
    IDataverseClient dataverse,
    IMigrationStore store,
    CaseViewService views,
    TimeProvider clock)
{
    private sealed record ActivityRequest(string? Type, string? Summary);
    private sealed record AssignRequest(string? AgentId, int? ExpectedVersion);

    public async Task<ApiResult> GetViewAsync(string id, string? apiKey, string? role, string correlationId, CancellationToken ct = default)
    {
        if (access.Check(apiKey, role, correlationId) is { } denied) return denied;
        var view = await views.GetAsync(id, ct);
        return view is null ? NotFound(correlationId) : ApiResult.Ok(view);
    }

    public async Task<ApiResult> AddActivityAsync(string id, byte[] body, string? apiKey, string? role, string correlationId, CancellationToken ct = default)
    {
        if (access.Check(apiKey, role, correlationId) is { } denied) return denied;
        var record = await dataverse.FindAsync(id, ct);
        if (record is null) return NotFound(correlationId);

        var request = ApiResult.Read<ActivityRequest>(body);
        ActivityType? type = request?.Type?.ToLowerInvariant() switch
        {
            "call" => ActivityType.Call,
            "note" => ActivityType.Note,
            _ => null,
        };
        var summary = request?.Summary?.Trim();
        if (type is null || string.IsNullOrEmpty(summary) || summary.Length > 2000)
            return ApiResult.Problem(400, "type must be Call or Note, and summary must be 1 to 2000 characters", correlationId);

        var activity = new Activity
        {
            Id = Guid.NewGuid(), CrmRecordId = record.CrmRecordId, Type = type.Value, Summary = summary,
            CreatedBy = role!, CreatedAtUtc = clock.GetUtcNow().UtcDateTime, CorrelationId = correlationId,
        };
        await dataverse.AddActivityAsync(activity, ct);
        await AuditAsync(role!, "ActivityAdded",
            new { logicsCaseId = record.LogicsCaseId, activityId = activity.Id, type = type.ToString() }, correlationId, ct);
        return ApiResult.Ok(new { activityId = activity.Id }, 201);
    }

    public async Task<ApiResult> AssignAsync(string id, byte[] body, string? apiKey, string? role, string correlationId, CancellationToken ct = default)
    {
        if (access.Check(apiKey, role, correlationId) is { } denied) return denied;
        if (!string.Equals(role, AccessPolicy.Manager, StringComparison.OrdinalIgnoreCase))
            return ApiResult.Problem(403, "Only a Manager may assign cases", correlationId);

        var record = await dataverse.FindAsync(id, ct);
        if (record is null) return NotFound(correlationId);

        var request = ApiResult.Read<AssignRequest>(body);
        var agentId = request?.AgentId?.Trim();
        if (string.IsNullOrEmpty(agentId) || agentId.Length > 50 || request!.ExpectedVersion is not { } expected)
            return ApiResult.Problem(400, "agentId and expectedVersion are required", correlationId);

        if (record.Version != expected || !await dataverse.AssignAsync(record, agentId, expected, ct))
            return ApiResult.Problem(409, "The case was changed since expectedVersion", correlationId);

        await AuditAsync(role!, "Assigned",
            new { logicsCaseId = record.LogicsCaseId, agentId, version = expected + 1 }, correlationId, ct);
        return ApiResult.Ok(new { crmRecordId = record.CrmRecordId, logicsCaseId = record.LogicsCaseId, assignedAgentId = agentId, version = expected + 1 });
    }

    private static ApiResult NotFound(string correlationId) => ApiResult.Problem(404, "Case not found", correlationId);

    private Task AuditAsync(string actor, string action, object metadata, string correlationId, CancellationToken ct) =>
        store.AddAuditAsync(new AuditEvent
        {
            CorrelationId = correlationId, Actor = actor, Action = action,
            Metadata = JsonSerializer.Serialize(metadata), OccurredUtc = clock.GetUtcNow().UtcDateTime,
        }, ct);
}
