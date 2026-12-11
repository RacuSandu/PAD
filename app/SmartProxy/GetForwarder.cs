namespace SmartProxy;

// Citirile (GET) se impart intre instantele DW prin Round-Robin, cu circuit breaker si failover pe urmatoarea.
// Instantele "in urma" (cu scrieri in asteptare in coada) sunt evitate: ar putea servi date vechi.
public class GetForwarder
{
    // antete care nu se retransmit (hop-by-hop; compresia nu e gestionata de proxy)
    private static readonly HashSet<string> SkipHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection", "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization",
        "TE", "Trailer", "Transfer-Encoding", "Upgrade", "Host", "Accept-Encoding"
    };

    private readonly InstanceRegistry _registry;
    private readonly CircuitBreakerRegistry _breakers;
    private readonly WriteQueue _queue;
    private readonly DwClient _client;
    private int _next;

    public GetForwarder(InstanceRegistry registry, CircuitBreakerRegistry breakers, WriteQueue queue, DwClient client)
    {
        _registry = registry;
        _breakers = breakers;
        _queue = queue;
        _client = client;
    }

    // null = nicio instanta nu a raspuns
    public async Task<ForwardResult?> ForwardAsync(HttpRequest request, string clientIp, CancellationToken ct)
    {
        await _registry.EnsureLoadedAsync(ct);

        List<DwInstance> healthy = _registry.Instances.Where(i => i.Healthy).ToList();
        List<DwInstance> upToDate = healthy.Where(i => _queue.Count(i.Id) == 0).ToList();
        List<DwInstance> candidates = upToDate.Count > 0 ? upToDate : healthy;
        if (candidates.Count == 0) return null;

        var headers = new List<KeyValuePair<string, string>>();
        foreach (var header in request.Headers)
        {
            if (SkipHeaders.Contains(header.Key) || header.Key.StartsWith("Content-", StringComparison.OrdinalIgnoreCase))
                continue;
            headers.Add(new(header.Key, string.Join(", ", header.Value.ToArray())));
        }
        headers.Add(new("X-Forwarded-For", clientIp));

        string pathAndQuery = request.Path.ToUriComponent() + request.QueryString.ToUriComponent();

        // Round-Robin: contor atomic; apoi, daca instanta aleasa nu raspunde, incercam urmatoarea
        int start = Interlocked.Increment(ref _next) & int.MaxValue;

        for (int n = 0; n < candidates.Count; n++)
        {
            DwInstance instance = candidates[(start + n) % candidates.Count];
            if (!_breakers.AllowRequest(instance.Id)) continue;

            InstanceCounters counters = _registry.CountersFor(instance.Id);
            try
            {
                ForwardResult result = await _client.SendAsync(instance, "GET", pathAndQuery, headers, null, null, ct);

                if (result.Status >= 500)
                {
                    _breakers.RecordFailure(instance.Id);
                    counters.Failure();
                    Console.WriteLine($"[Proxy] GET {pathAndQuery} pe {instance.Id}: {result.Status}, incerc alta instanta.");
                    continue;
                }

                _breakers.RecordSuccess(instance.Id);
                counters.Request();
                return result;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _breakers.Release(instance.Id);
                throw;   // clientul a plecat, nu e vina instantei
            }
            catch (Exception ex)
            {
                _breakers.RecordFailure(instance.Id);
                counters.Failure();
                Console.WriteLine($"[Proxy] GET {pathAndQuery} pe {instance.Id} a esuat ({ex.GetType().Name}), incerc alta instanta.");
            }
        }

        return null;
    }
}
