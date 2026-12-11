using System.Collections.Concurrent;
using Consul;

namespace SmartProxy;

public record DwInstance(string Id, Uri BaseUri, bool Healthy);

// Contoare simple per instanta (pentru /proxy/stats)
public class InstanceCounters
{
    private long _requests;
    private long _failures;

    public long Requests => Interlocked.Read(ref _requests);
    public long Failures => Interlocked.Read(ref _failures);

    public void Request() => Interlocked.Increment(ref _requests);
    public void Failure() => Interlocked.Increment(ref _failures);
}

// Service discovery: afla din Consul ce instante DW exista si daca sunt sanatoase.
// Instantele cazute raman in lista (marcate nesanatoase), ca sa le putem tine evidenta si sa le retrimitem scrierile.
public class InstanceRegistry
{
    private readonly ConcurrentDictionary<string, DwInstance> _known = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
    private readonly ConcurrentDictionary<string, InstanceCounters> _counters = new();
    private readonly IConsulClient _consul;
    private readonly string _serviceName;

    public InstanceRegistry(string consulAddress, string serviceName)
    {
        _consul = new ConsulClient(config => config.Address = new Uri(consulAddress));
        _serviceName = serviceName;
    }

    // Ordonate dupa Id: ordine fixa pentru lock-uri (evita deadlock-ul cand blocam mai multe instante)
    public IReadOnlyList<DwInstance> Instances =>
        _known.Values.OrderBy(i => i.Id, StringComparer.Ordinal).ToList();

    // Un lock per instanta: garanteaza ca scrierile ajung pe fiecare instanta in aceeasi ordine
    public SemaphoreSlim LockFor(string id) => _locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));

    public InstanceCounters CountersFor(string id) => _counters.GetOrAdd(id, _ => new InstanceCounters());

    public async Task EnsureLoadedAsync(CancellationToken ct)
    {
        if (_known.IsEmpty) await RefreshAsync(ct);
    }

    public async Task RefreshAsync(CancellationToken ct)
    {
        try
        {
            // passingOnly = false: vrem si instantele "critical", ca sa le putem tine in evidenta
            var result = await _consul.Health.Service(_serviceName, "", false, ct);
            var seen = new HashSet<string>();

            foreach (var entry in result.Response)
            {
                bool healthy = entry.Checks.All(c => c.Status.Status == "passing");
                var uri = new Uri($"http://{entry.Service.Address}:{entry.Service.Port}");
                _known[entry.Service.ID] = new DwInstance(entry.Service.ID, uri, healthy);
                seen.Add(entry.Service.ID);
            }

            // Instante disparute din Consul: le pastram, dar nesanatoase
            foreach (var kv in _known)
            {
                if (!seen.Contains(kv.Key) && kv.Value.Healthy)
                    _known[kv.Key] = kv.Value with { Healthy = false };
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Console.WriteLine($"[Proxy] Consul indisponibil la reimprospatare: {ex.Message}");
        }
    }
}
