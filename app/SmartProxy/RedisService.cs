using System.Text.Json;
using StackExchange.Redis;

namespace SmartProxy;

// Un raspuns HTTP memorat in cache
public class CachedResponse
{
    public int Status { get; set; }
    public string? ContentType { get; set; }
    public string Node { get; set; } = "";
    public byte[] Body { get; set; } = Array.Empty<byte>();
}

// Tot ce tine de Redis. Redis este "optional" pentru functionare: daca nu raspunde,
// proxy-ul continua sa trimita cererile direct la DW (fara cache), nu se opreste.
// Scrierile merg la nodul master; citirile pot fi servite si de replici (copiile de rezerva).
public class RedisService
{
    private static readonly TimeSpan ClientTtl = TimeSpan.FromMinutes(15);

    private readonly ConnectionMultiplexer _redis;
    private readonly TimeSpan _cacheTtl;
    private long _lastWarning;

    public RedisService(string connectionString, int cacheTtlSeconds)
    {
        ConfigurationOptions options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;   // proxy-ul porneste chiar daca Redis nu e gata inca
        options.ConnectTimeout = 3000;
        options.SyncTimeout = 2000;
        options.AsyncTimeout = 2000;

        // Redis gestionat in cloud (TLS, certificat al furnizorului): in reteaua privata a proiectului putem
        // sari peste validarea certificatului prin REDIS_SKIP_CERT_VALIDATION=true.
        if (string.Equals(Environment.GetEnvironmentVariable("REDIS_SKIP_CERT_VALIDATION"), "true", StringComparison.OrdinalIgnoreCase))
            options.CertificateValidation += (_, _, _, _) => true;

        _redis = ConnectionMultiplexer.Connect(options);
        _cacheTtl = TimeSpan.FromSeconds(cacheTtlSeconds);
    }

    public int CacheTtlSeconds => (int)_cacheTtl.TotalSeconds;

    // ------------------------------------------------------------------ CACHE

    public async Task<CachedResponse?> GetCachedAsync(string key)
    {
        try
        {
            RedisValue value = await _redis.GetDatabase().StringGetAsync(key, CommandFlags.PreferReplica);
            return value.IsNullOrEmpty ? null : JsonSerializer.Deserialize<CachedResponse>(value.ToString());
        }
        catch (Exception ex)
        {
            Warn(ex);
            return null;
        }
    }

    // Raspunsul expira singur dupa TTL: asa nu servim date vechi la nesfarsit
    public async Task SetCachedAsync(string key, CachedResponse response)
    {
        try
        {
            await _redis.GetDatabase().StringSetAsync(key, JsonSerializer.Serialize(response), _cacheTtl);
        }
        catch (Exception ex)
        {
            Warn(ex);
        }
    }

    // Dupa o modificare de date (PUT/POST) stergem tot cache-ul, ca clientii sa nu vada date invechite
    public async Task InvalidateCacheAsync()
    {
        try
        {
            IDatabase db = _redis.GetDatabase();
            foreach (IServer server in _redis.GetServers().Where(s => s.IsConnected && !s.IsReplica))
            {
                var keys = new List<RedisKey>();
                await foreach (RedisKey key in server.KeysAsync(pattern: "cache:*"))
                    keys.Add(key);

                if (keys.Count > 0)
                    await db.KeyDeleteAsync(keys.ToArray());
            }
        }
        catch (Exception ex)
        {
            Warn(ex);
        }
    }

    public async Task CountAsync(string counter)
    {
        try { await _redis.GetDatabase().StringIncrementAsync("stats:cache:" + counter); }
        catch (Exception ex) { Warn(ex); }
    }

    public async Task<long> GetCounterAsync(string counter)
    {
        try
        {
            RedisValue value = await _redis.GetDatabase().StringGetAsync("stats:cache:" + counter, CommandFlags.PreferReplica);
            return long.TryParse(value.ToString(), out long n) ? n : 0;
        }
        catch (Exception ex)
        {
            Warn(ex);
            return 0;
        }
    }

    // ------------------------------------------- COADA DE SCRIERI (replicare spre instantele cazute)
    // Scrierile se citesc/scriu mereu pe master (nu pe replici), ca sa nu citim o coada invechita.

    public async Task<bool> ListPushAsync(string key, string value)
    {
        try
        {
            await _redis.GetDatabase().ListRightPushAsync(key, value);
            return true;
        }
        catch (Exception ex)
        {
            Warn(ex);
            return false;
        }
    }

    public async Task<string?> ListPeekAsync(string key)
    {
        try
        {
            RedisValue value = await _redis.GetDatabase().ListGetByIndexAsync(key, 0);
            return value.IsNullOrEmpty ? null : value.ToString();
        }
        catch (Exception ex)
        {
            Warn(ex);
            return null;
        }
    }

    public async Task ListPopAsync(string key)
    {
        try { await _redis.GetDatabase().ListLeftPopAsync(key); }
        catch (Exception ex) { Warn(ex); }
    }

    // -1 = eroare (Redis indisponibil)
    public async Task<long> ListLengthAsync(string key)
    {
        try { return await _redis.GetDatabase().ListLengthAsync(key); }
        catch (Exception ex) { Warn(ex); return -1; }
    }

    // ------------------------------------------------------- CLIENTI (smart proxy)

    // Smart proxy: tine evidenta clientilor conectati (cine, de cand, cate cereri) intr-un hash Redis
    // per client, care expira dupa 15 minute de inactivitate.
    public async Task TouchClientAsync(string ip, string userAgent, string path)
    {
        try
        {
            IDatabase db = _redis.GetDatabase();
            string key = $"client:{ip}";
            string now = DateTime.UtcNow.ToString("O");

            Task[] tasks =
            {
                db.HashSetAsync(key, "first_seen", now, When.NotExists),
                db.HashSetAsync(key, new[]
                {
                    new HashEntry("last_seen", now),
                    new HashEntry("last_path", path),
                    new HashEntry("user_agent", userAgent)
                }),
                db.HashIncrementAsync(key, "requests"),
                db.KeyExpireAsync(key, ClientTtl)
            };
            await Task.WhenAll(tasks);
        }
        catch (Exception ex)
        {
            Warn(ex);
        }
    }

    public async Task<List<Dictionary<string, string>>> GetClientsAsync()
    {
        var clients = new List<Dictionary<string, string>>();
        try
        {
            IDatabase db = _redis.GetDatabase();
            IServer? server = _redis.GetServers().FirstOrDefault(s => s.IsConnected);
            if (server == null) return clients;

            await foreach (RedisKey key in server.KeysAsync(pattern: "client:*"))
            {
                HashEntry[] entries = await db.HashGetAllAsync(key, CommandFlags.PreferReplica);
                var client = entries.ToDictionary(e => e.Name.ToString(), e => e.Value.ToString());
                client["client"] = key.ToString().Substring("client:".Length);
                clients.Add(client);
            }
        }
        catch (Exception ex)
        {
            Warn(ex);
        }
        return clients;
    }

    // ------------------------------------------------------------------ STARE

    public async Task<bool> PingAsync()
    {
        try
        {
            await _redis.GetDatabase().PingAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public IEnumerable<object> DescribeServers() =>
        _redis.GetServers().Select(s => (object)new
        {
            endpoint = s.EndPoint.ToString(),
            role = s.IsReplica ? "replica (backup)" : "master",
            connected = s.IsConnected
        });

    // Avertisment, cel mult o data la 5 secunde, ca sa nu umplem consola
    private void Warn(Exception ex)
    {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastWarning) < 5000) return;
        Interlocked.Exchange(ref _lastWarning, now);
        Console.WriteLine($"[Proxy] Redis indisponibil ({ex.GetType().Name}); continui fara cache.");
    }
}
