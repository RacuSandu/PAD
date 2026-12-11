using System.Text;

namespace SmartProxy;

// Replicarea scrierilor. Fiecare instanta DW are baza ei de date, separata fizic, deci fiecare PUT/POST
// trebuie aplicat pe TOATE instantele ca bazele sa ramana identice (fiecare baza = copie de rezerva a celorlalte).
//   1. blocam toate instantele (in ordine fixa) ca scrierile sa aiba aceeasi ordine peste tot;
//   2. trimitem scrierea tuturor, in paralel;
//   3. instantele care nu au raspuns (cazute / cu coada nevida) primesc scrierea in coada Redis, pentru mai tarziu;
//   4. clientul primeste raspunsul unei instante care a aplicat scrierea.
public class WriteSyncService
{
    private readonly InstanceRegistry _registry;
    private readonly WriteQueue _queue;
    private readonly CircuitBreakerRegistry _breakers;
    private readonly RedisService _redis;
    private readonly DwClient _client;

    public WriteSyncService(InstanceRegistry registry, WriteQueue queue, CircuitBreakerRegistry breakers,
        RedisService redis, DwClient client)
    {
        _registry = registry;
        _queue = queue;
        _breakers = breakers;
        _redis = redis;
        _client = client;
    }

    public async Task<ForwardResult> BroadcastAsync(PendingWrite write, string clientIp, CancellationToken ct)
    {
        await _registry.EnsureLoadedAsync(ct);

        List<DwInstance> instances = _registry.Instances.ToList();
        if (instances.Count == 0)
            return Error(503, "Nicio instanta DW cunoscuta.");

        var acquired = new List<SemaphoreSlim>();
        try
        {
            foreach (DwInstance instance in instances)
            {
                SemaphoreSlim gate = _registry.LockFor(instance.Id);
                await gate.WaitAsync(ct);
                acquired.Add(gate);
            }

            // Din acest punct nu mai anulam: o scriere inceputa trebuie dusa pana la capat pe toate instantele,
            // chiar daca clientul inchide conexiunea.
            Attempt[] attempts = await Task.WhenAll(instances.Select(i => AttemptAsync(i, write, clientIp)));
            List<Attempt> applied = attempts.Where(a => a.Outcome == Outcome.Applied).ToList();

            if (applied.Count > 0)
            {
                foreach (Attempt failed in attempts.Where(a => a.Outcome == Outcome.Failed))
                {
                    await _queue.EnqueueAsync(failed.Instance.Id, write);
                    Console.WriteLine($"[Proxy] {write.Method} {write.PathAndQuery} pus in coada pentru {failed.Instance.Id} (in coada: {_queue.Count(failed.Instance.Id)}).");
                }

                await _redis.InvalidateCacheAsync();
                return applied[0].Result!;
            }

            // Nicio instanta nu a aplicat scrierea
            Attempt? rejected = attempts.FirstOrDefault(a => a.Outcome == Outcome.Rejected);
            if (rejected != null) return rejected.Result!;   // 400/404...: cererea e gresita, nu o punem in coada

            return Error(503, "Nicio instanta DW disponibila; scrierea nu a fost aplicata.");
        }
        finally
        {
            foreach (SemaphoreSlim gate in acquired) gate.Release();
        }
    }

    // O instanta nesanatoasa, cu scrieri deja in coada (ar fi depasite) sau cu circuitul deschis nu primeste scrierea direct.
    private Task<Attempt> AttemptAsync(DwInstance instance, PendingWrite write, string clientIp)
    {
        if (!instance.Healthy || _queue.Count(instance.Id) > 0 || !_breakers.AllowRequest(instance.Id))
            return Task.FromResult(new Attempt(instance, Outcome.Failed, null));

        return SendAsync(instance, write, clientIp);
    }

    // Folosita si de ReplayService (clientIp = null)
    public async Task<Attempt> SendAsync(DwInstance instance, PendingWrite write, string? clientIp)
    {
        var headers = new List<KeyValuePair<string, string>>
        {
            new("Accept", write.Accept),
            new("X-Timestamp", write.TimestampUtc.ToString("O"))   // aceeasi ora pe toate instantele
        };
        if (clientIp != null) headers.Add(new("X-Forwarded-For", clientIp));

        byte[]? body = write.Body == null ? null : Encoding.UTF8.GetBytes(write.Body);
        InstanceCounters counters = _registry.CountersFor(instance.Id);

        try
        {
            ForwardResult result = await _client.SendAsync(
                instance, write.Method, write.PathAndQuery, headers, body, write.ContentType, CancellationToken.None);

            Outcome outcome = result.Status is >= 200 and < 300 ? Outcome.Applied
                            : result.Status is >= 400 and < 500 ? Outcome.Rejected
                            : Outcome.Failed;

            if (outcome == Outcome.Failed)
            {
                _breakers.RecordFailure(instance.Id);
                counters.Failure();
            }
            else
            {
                _breakers.RecordSuccess(instance.Id);
                counters.Request();
            }

            return new Attempt(instance, outcome, result);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Proxy] {write.Method} catre {instance.Id} a esuat: {ex.Message}");
            _breakers.RecordFailure(instance.Id);
            counters.Failure();
            return new Attempt(instance, Outcome.Failed, null);
        }
    }

    private static ForwardResult Error(int status, string message) =>
        new(status, "application/json", Encoding.UTF8.GetBytes($"{{\"message\":\"{message}\"}}"), "-", null, null);
}
