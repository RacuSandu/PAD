using SmartProxy;

// ---------- configurare (variabile de mediu: docker-compose / cloud) ----------
string consulAddress = Env("CONSUL_ADDRESS", "http://localhost:8500");
string serviceName = Env("SERVICE_NAME", "dw");
string redisConnection = Env("REDIS_CONNECTION", "localhost:6379");
int cacheTtlSeconds = int.Parse(Env("CACHE_TTL_SECONDS", "30"));

var builder = WebApplication.CreateBuilder(args);

// Instantele DW se afla prin Consul (service discovery), nu dintr-o lista fixa
builder.Services.AddSingleton(new InstanceRegistry(consulAddress, serviceName));
builder.Services.AddSingleton<CircuitBreakerRegistry>();
builder.Services.AddSingleton(new RedisService(redisConnection, cacheTtlSeconds));
builder.Services.AddSingleton<WriteQueue>();
builder.Services.AddSingleton<DwClient>();
builder.Services.AddSingleton<GetForwarder>();
builder.Services.AddSingleton<WriteSyncService>();
builder.Services.AddSingleton<ProxyHandler>();
builder.Services.AddHostedService<ReplayService>();   // reimprospateaza instantele si retrimite scrierile din coada

var app = builder.Build();

// Interfata web (wwwroot/index.html) este servita direct de proxy la adresa /
app.UseStaticFiles();
// Ruta "/" trebuie declarata explicit: altfel o preia ruta generala "/{**path}" (proxy) inaintea fisierelor statice
app.MapGet("/", () => Results.File(Path.Combine(app.Environment.WebRootPath, "index.html"), "text/html"));

// Cai proprii ale proxy-ului (nu se trimit la DW):
app.MapGet("/proxy/stats", async (ProxyHandler proxy) => Results.Json(await proxy.GetStatsAsync()));
app.MapGet("/proxy/clients", async (ProxyHandler proxy) => Results.Json(await proxy.GetClientsAsync()));

// Orice alta cerere este preluata de proxy: GET merge la o instanta (Round-Robin), PUT/POST la toate instantele
app.Map("/{**path}", (HttpContext context, ProxyHandler proxy) => proxy.HandleAsync(context));

Console.WriteLine($"[Proxy] Consul: {consulAddress} | serviciu: {serviceName} | cache TTL: {cacheTtlSeconds}s");
app.Run();

static string Env(string key, string fallback) => Environment.GetEnvironmentVariable(key) ?? fallback;
