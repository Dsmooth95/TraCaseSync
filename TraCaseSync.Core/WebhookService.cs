using System.Security.Cryptography;

namespace TraCaseSync.Core;

public sealed class WebhookService(
    ApiSecurityOptions options,
    IIdempotencyStore idempotency,
    CaseSynchronizer synchronizer,
    TimeProvider clock)
{
    public async Task<ApiResult> HandleAsync(
        byte[] body, string? signature, string? timestamp, string? idempotencyKey, string correlationId, CancellationToken ct = default)
    {
        if (!IsSigned(body, timestamp, signature))
            return ApiResult.Problem(401, "Invalid webhook signature or timestamp", correlationId);
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 200)
            return ApiResult.Problem(400, "Idempotency-Key header is required (up to 200 characters)", correlationId);

        var hash = Convert.ToHexString(SHA256.HashData(body));
        var reservation = new IdempotencyRecord { Key = idempotencyKey, BodyHash = hash, CreatedAtUtc = clock.GetUtcNow().UtcDateTime };
        if (!await idempotency.TryReserveAsync(reservation, ct))
        {
            var first = await idempotency.GetAsync(idempotencyKey, ct);
            if (first is not null && first.BodyHash != hash)
                return ApiResult.Problem(422, "Idempotency-Key was already used with a different body", correlationId);
            return first is { Status: { } status, ResponseJson: { } json }
                ? new ApiResult(status, json)
                : ApiResult.Problem(409, "A request with this Idempotency-Key is still in progress", correlationId);
        }

        var completed = false;
        try
        {
            var result = await ProcessAsync(body, correlationId, ct);
            await idempotency.CompleteAsync(idempotencyKey, result, CancellationToken.None);
            completed = true;
            return result;
        }
        finally
        {
            // A failed attempt frees the key so the sender can retry.
            if (!completed) await idempotency.ReleaseAsync(idempotencyKey, CancellationToken.None);
        }
    }

    // The previous secret is accepted only during a rotation, and never without a current one.
    private bool IsSigned(byte[] body, string? timestamp, string? signature)
    {
        var now = clock.GetUtcNow();
        if (string.IsNullOrWhiteSpace(options.WebhookSecret)) return false;
        return WebhookSignature.IsValid(options.WebhookSecret, timestamp, signature, body, now)
            || WebhookSignature.IsValid(options.PreviousWebhookSecret, timestamp, signature, body, now);
    }

    private async Task<ApiResult> ProcessAsync(byte[] body, string correlationId, CancellationToken ct)
    {
        var source = ApiResult.Read<LegacyCase>(body);
        if (source is null) return ApiResult.Problem(400, "Body is not a valid case", correlationId);

        var mapped = CaseMapper.Map(source);
        if (mapped is MapResult.Failure failure)
            return ApiResult.Problem(400, "Invalid record: " + string.Join("; ", failure.Reasons), correlationId);

        var dto = ((MapResult.Success)mapped).Case;
        var (outcome, reason) = await synchronizer.ApplyAsync(dto, "webhook", correlationId, null, ct);
        return ApiResult.Ok(
            new { logicsCaseId = dto.LogicsCaseId, outcome, reason },
            outcome == RecordOutcome.Created ? 201 : 200);
    }
}
