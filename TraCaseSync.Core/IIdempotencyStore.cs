namespace TraCaseSync.Core;

public interface IIdempotencyStore
{
    /// <summary>Returns false when the key already exists.</summary>
    Task<bool> TryReserveAsync(IdempotencyRecord record, CancellationToken ct = default);
    Task<IdempotencyRecord?> GetAsync(string key, CancellationToken ct = default);
    Task CompleteAsync(string key, ApiResult result, CancellationToken ct = default);
    Task ReleaseAsync(string key, CancellationToken ct = default);
}
