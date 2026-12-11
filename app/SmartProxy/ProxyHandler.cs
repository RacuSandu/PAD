using System.Text;

namespace SmartProxy;

// Inima proxy-ului. Pentru fiecare cerere a clientului:
//   1. noteaza clientul in Redis (smart proxy);
//   2. GET: daca exista in cache -> raspunde imediat (HIT); altfel il trimite unei instante DW (Round-Robin,
//      circuit breaker, failover) si salveaza raspunsul in cache;
//   3. PUT/POST: scrierea se trimite pe TOATE instantele DW (fiecare are baza ei de date); instantele cazute
//      o primesc mai tarziu din coada Redis; cache-ul se sterge;
//   4. trimite raspunsul final clientului.
public class ProxyHandler
{
    // aceste cai nu se pun in cache (date care trebuie sa fie mereu proaspete)
    private static readonly string[] NoCachePrefixes = { "/update", "/health" };

    private readonly GetForwarder _getForwarder;
    private readonly WriteSyncService _writeSync;
    private readonly InstanceRegistry _registry;
    private readonly CircuitBreakerRegistry _breakers;
    private readonly WriteQueue _queue;
    private readonly RedisService _redis;

    public ProxyHandler(GetForwarder getForwarder, WriteSyncService writeSync, InstanceRegistry registry,
        CircuitBreakerRegistry breakers, WriteQueue queue, RedisService redis)
    {
        _getForwarder = getForwarder;
        _writeSync = writeSync;
        _registry = registry;
        _breakers = breakers;
        _queue = queue;
        _redis = redis;
    }

    public async Task HandleAsync(HttpContext context)
    {
        HttpRequest request = context.Request;
        string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "necunoscut";

        // 1) smart proxy: evidenta clientilor in Redis
        await _redis.TouchClientAsync(clientIp, request.Headers.UserAgent.ToString(), request.Path);

        if (HttpMethods.IsGet(request.Method))
            await HandleGetAsync(context, request, clientIp);
        else if (HttpMethods.IsPut(request.Method) || HttpMethods.IsPost(request.Method) || HttpMethods.IsDelete(request.Method))
            await HandleWriteAsync(context, request, clientIp);
        else
            await WriteResponseAsync(context, StatusCodes.Status405MethodNotAllowed, null, Array.Empty<byte>(), "-", null, null, "BYPASS");
    }

    // ------------------------------------------------------------------ GET

    private async Task HandleGetAsync(HttpContext context, HttpRequest request, string clientIp)
    {
        bool cacheable = !NoCachePrefixes.Any(p => request.Path.StartsWithSegments(p));
        string? cacheKey = cacheable ? BuildCacheKey(request) : null;

        // "Cache-Control: no-cache" de la client = vrea un raspuns proaspat (sarim peste cache, dar il reimprospatam)
        bool clientWantsFresh = request.Headers.CacheControl.ToString()
            .Contains("no-cache", StringComparison.OrdinalIgnoreCase);

        if (cacheKey != null && !clientWantsFresh)
        {
            CachedResponse? cached = await _redis.GetCachedAsync(cacheKey);
            if (cached != null)
            {
                await _redis.CountAsync("hit");
                await WriteResponseAsync(context, cached.Status, cached.ContentType, cached.Body, cached.Node, null, null, "HIT");
                return;
            }
            await _redis.CountAsync("miss");
        }

        ForwardResult? result;
        try
        {
            result = await _getForwarder.ForwardAsync(request, clientIp, context.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            return; // clientul a inchis conexiunea
        }

        if (result == null)
        {
            byte[] error = Encoding.UTF8.GetBytes("{\"message\":\"Nicio instanta DW nu raspunde.\"}");
            await WriteResponseAsync(context, StatusCodes.Status503ServiceUnavailable, "application/json", error, "-", null, null, "MISS");
            return;
        }

        string cacheState = "BYPASS";
        if (cacheKey != null)
        {
            cacheState = clientWantsFresh ? "REFRESH" : "MISS";
            if (result.Status == StatusCodes.Status200OK)
            {
                await _redis.SetCachedAsync(cacheKey, new CachedResponse
                {
                    Status = result.Status,
                    ContentType = result.ContentType,
                    Node = result.Node,
                    Body = result.Body
                });
            }
        }

        await WriteResponseAsync(context, result.Status, result.ContentType, result.Body, result.Node,
            result.Location, result.LastModified, cacheState);
    }

    // ------------------------------------------------------------------ PUT / POST / DELETE

    private async Task HandleWriteAsync(HttpContext context, HttpRequest request, string clientIp)
    {
        byte[] bodyBytes = await ReadBodyAsync(request);
        string accept = request.Headers.Accept.ToString();

        var write = new PendingWrite(
            request.Method,
            request.Path.ToUriComponent() + request.QueryString.ToUriComponent(),
            bodyBytes.Length > 0 ? Encoding.UTF8.GetString(bodyBytes) : null,
            string.IsNullOrEmpty(request.ContentType) ? "application/json" : request.ContentType,
            string.IsNullOrWhiteSpace(accept) ? "application/json" : accept,
            DateTime.UtcNow);   // ora scrierii o stabileste proxy-ul: aceeasi pe toate instantele

        ForwardResult result;
        try
        {
            result = await _writeSync.BroadcastAsync(write, clientIp, context.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        string cacheState = result.Status < 400 ? "INVALIDATED" : "BYPASS";
        await WriteResponseAsync(context, result.Status, result.ContentType, result.Body, result.Node,
            result.Location, result.LastModified, cacheState);
    }

    // ------------------------------------------------------------------ utilitare

    // Cheia din cache = calea + parametrii + formatul cerut (JSON si XML au continut diferit)
    internal static string BuildCacheKey(HttpRequest request)
    {
        string format = request.Query["format"].ToString().ToLowerInvariant();
        if (format != "xml" && format != "json")
        {
            string accept = request.Headers.Accept.ToString();
            format = accept.Contains("xml", StringComparison.OrdinalIgnoreCase) ? "xml" : "json";
        }

        return $"cache:{request.Path.ToUriComponent()}{request.QueryString.ToUriComponent()}|{format}";
    }

    private static async Task<byte[]> ReadBodyAsync(HttpRequest request)
    {
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private static async Task WriteResponseAsync(HttpContext context, int status, string? contentType, byte[] body,
        string node, string? location, string? lastModified, string cacheState)
    {
        HttpResponse response = context.Response;
        response.StatusCode = status;
        response.Headers["X-Cache"] = cacheState;
        response.Headers["X-Served-By"] = node;
        response.Headers["X-Proxy"] = "smart-proxy";
        if (location != null) response.Headers["Location"] = location;
        if (lastModified != null) response.Headers["Last-Modified"] = lastModified;

        if (status is StatusCodes.Status204NoContent or StatusCodes.Status304NotModified || body.Length == 0) return;

        if (contentType != null) response.ContentType = contentType;
        response.ContentLength = body.Length;
        await response.Body.WriteAsync(body);
    }

    public async Task<object> GetStatsAsync() => new
    {
        loadBalancer = new
        {
            algorithm = "round-robin + circuit breaker; instante descoperite prin Consul",
            instances = _registry.Instances.Select(i =>
            {
                InstanceCounters counters = _registry.CountersFor(i.Id);
                return new
                {
                    id = i.Id,
                    address = i.BaseUri.ToString(),
                    healthy = i.Healthy,
                    circuit = _breakers.State(i.Id),
                    pendingWrites = _queue.Count(i.Id),
                    requests = counters.Requests,
                    failures = counters.Failures
                };
            })
        },
        cache = new
        {
            ttlSeconds = _redis.CacheTtlSeconds,
            hits = await _redis.GetCounterAsync("hit"),
            misses = await _redis.GetCounterAsync("miss")
        },
        redis = new
        {
            available = await _redis.PingAsync(),
            servers = _redis.DescribeServers()
        }
    };

    public Task<List<Dictionary<string, string>>> GetClientsAsync() => _redis.GetClientsAsync();
}
