using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TraCaseSync.Core;

namespace TraCaseSync.Infrastructure;

public sealed class EfIdempotencyStore(IDbContextFactory<AppDbContext> factory) : IIdempotencyStore
{
    private const int SqliteConstraintViolation = 19;

    public async Task<bool> TryReserveAsync(IdempotencyRecord record, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        db.Add(record);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: SqliteConstraintViolation })
        {
            return false;
        }
    }

    public async Task<IdempotencyRecord?> GetAsync(string key, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.IdempotencyRecords.AsNoTracking().SingleOrDefaultAsync(r => r.Key == key, ct);
    }

    public async Task CompleteAsync(string key, ApiResult result, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.IdempotencyRecords.Where(r => r.Key == key).ExecuteUpdateAsync(
            s => s.SetProperty(r => r.Status, result.Status).SetProperty(r => r.ResponseJson, result.Json), ct);
    }

    public async Task ReleaseAsync(string key, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.IdempotencyRecords.Where(r => r.Key == key).ExecuteDeleteAsync(ct);
    }
}
