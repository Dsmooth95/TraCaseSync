using Microsoft.Extensions.Caching.Memory;

namespace TraCaseSync.Core;

/// <summary>Caches the Dataverse part of a case under both of its IDs.</summary>
public sealed class DataverseCaseCache(IMemoryCache cache)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    public bool TryGet(string id, out CrmCase? value) => cache.TryGetValue(Key(id), out value);

    public void Set(CrmCase value)
    {
        cache.Set(Key(value.LogicsCaseId), value, Lifetime);
        cache.Set(Key(value.CrmRecordId.ToString()), value, Lifetime);
    }

    public void Evict(string id)
    {
        if (TryGet(id, out var value) && value is not null)
        {
            cache.Remove(Key(value.LogicsCaseId));
            cache.Remove(Key(value.CrmRecordId.ToString()));
        }
        cache.Remove(Key(id));
    }

    private static string Key(string id) => "case:" + id;
}
