using System.Collections.Concurrent;
using System.Text.Json;

namespace SmartProxy;

// Coada de scrieri in asteptare, cate una pentru fiecare instanta DW (liste Redis: queue:<id>).
// Cand o instanta e indisponibila, scrierile pe care le-a ratat asteapta aici, in ordine,
// si sunt retrimise de ReplayService cand instanta revine. Redis are persistenta pe disc, deci
// coada supravietuieste si unei reporniri a proxy-ului.
// Numarul de elemente e tinut si in memorie, ca sa nu intrebam Redis la fiecare cerere.
public class WriteQueue
{
    private readonly RedisService _redis;
    private readonly ConcurrentDictionary<string, int> _counts = new();

    public WriteQueue(RedisService redis) => _redis = redis;

    private static string Key(string instanceId) => $"queue:{instanceId}";

    public int Count(string instanceId) => _counts.TryGetValue(instanceId, out int n) ? n : 0;

    public async Task EnqueueAsync(string instanceId, PendingWrite write)
    {
        if (await _redis.ListPushAsync(Key(instanceId), JsonSerializer.Serialize(write)))
        {
            _counts.AddOrUpdate(instanceId, 1, (_, n) => n + 1);
        }
        else
        {
            Console.WriteLine($"[Proxy] ATENTIE: Redis indisponibil, scrierea pentru {instanceId} NU a putut fi pusa in coada; datele pot diverge.");
        }
    }

    public async Task<PendingWrite?> PeekAsync(string instanceId)
    {
        string? json = await _redis.ListPeekAsync(Key(instanceId));
        return json == null ? null : JsonSerializer.Deserialize<PendingWrite>(json);
    }

    public async Task DequeueAsync(string instanceId)
    {
        await _redis.ListPopAsync(Key(instanceId));
        _counts.AddOrUpdate(instanceId, 0, (_, n) => Math.Max(0, n - 1));
    }

    // Reincarca numarul real din Redis (de ex. dupa repornirea proxy-ului)
    public async Task RefreshCountAsync(string instanceId)
    {
        long length = await _redis.ListLengthAsync(Key(instanceId));
        if (length >= 0) _counts[instanceId] = (int)length;
    }
}
