using System.Text.Json;

namespace TraCaseSync.Core;

/// <summary>Applies one mapped case to the target. Shared by migration and the webhook.</summary>
public sealed class CaseSynchronizer(
    IDataverseClient target, IMigrationStore store, SystemOfRecordOptions ownership, TimeProvider clock)
{
    public async Task<(RecordOutcome Outcome, string? Reason)> ApplyAsync(
        CrmCaseDto dto, string actor, string correlationId, Guid? batchId, CancellationToken ct = default)
    {
        var existing = await target.GetByAlternateKeyAsync(dto.LogicsCaseId, ct);
        if (existing is not null)
        {
            // After cutover Dataverse owns every field sync could rewrite, so sync only creates.
            if (ownership.CutoverComplete || existing.ContentHash == dto.ContentHash) return (RecordOutcome.Unchanged, null);
            if (existing.SourceLastModifiedUtc > dto.SourceLastModifiedUtc)
                return (RecordOutcome.Skipped, MigrationService.TargetNewerReason);
        }

        var outcome = await target.UpsertByAlternateKeyAsync(dto, ct) == UpsertResult.Created
            ? RecordOutcome.Created
            : RecordOutcome.Updated;
        await store.AddAuditAsync(new AuditEvent
        {
            CorrelationId = correlationId,
            Actor = actor,
            Action = outcome.ToString(),
            Metadata = JsonSerializer.Serialize(new { logicsCaseId = dto.LogicsCaseId, batchId }),
            OccurredUtc = clock.GetUtcNow().UtcDateTime,
        }, ct);
        return (outcome, null);
    }
}
