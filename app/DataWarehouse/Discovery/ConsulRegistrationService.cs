using Consul;

namespace DataWarehouse.Discovery;

// Setari din variabile de mediu (docker-compose.yml)
public record ServiceDiscoverySettings(
    string ConsulAddress,
    string ServiceName,
    string ServiceId,
    string ServiceHost,
    int ServicePort)
{
    public static ServiceDiscoverySettings FromEnvironment() => new(
        Env("CONSUL_ADDRESS", "http://consul:8500"),
        Env("SERVICE_NAME", "dw"),
        Env("SERVICE_ID", Environment.MachineName),
        Env("SERVICE_HOST", Environment.MachineName),
        int.Parse(Env("SERVICE_PORT", "8080")));

    private static string Env(string key, string fallback) =>
        Environment.GetEnvironmentVariable(key) ?? fallback;
}

// Service discovery: la pornire, nodul DW se inregistreaza singur in Consul. Consul apeleaza la fiecare secunda
// GET /health; proxy-ul intreaba Consul ce noduri exista si care sunt sanatoase. Un nod nou apare astfel
// automat in rotatie, fara sa modificam configuratia proxy-ului.
public class ConsulRegistrationService : IHostedService
{
    private readonly IConsulClient _consul;
    private readonly ServiceDiscoverySettings _settings;

    public ConsulRegistrationService(IConsulClient consul, ServiceDiscoverySettings settings)
    {
        _consul = consul;
        _settings = settings;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var registration = new AgentServiceRegistration
        {
            ID = _settings.ServiceId,
            Name = _settings.ServiceName,
            Address = _settings.ServiceHost,
            Port = _settings.ServicePort,
            Check = new AgentServiceCheck
            {
                HTTP = $"http://{_settings.ServiceHost}:{_settings.ServicePort}/health",
                Interval = TimeSpan.FromSeconds(1),
                Timeout = TimeSpan.FromSeconds(1)
                // Nu stergem automat nodul "critical": ramane in registru (nesanatos) si revine singur la "passing".
            }
        };

        // Consul poate fi inca in curs de pornire, deci incercam de mai multe ori
        for (int attempt = 1; attempt <= 30; attempt++)
        {
            try
            {
                await _consul.Agent.ServiceDeregister(registration.ID, cancellationToken);
                await _consul.Agent.ServiceRegister(registration, cancellationToken);
                Console.WriteLine($"[DW] Inregistrat in Consul ca '{registration.ID}' ({registration.Address}:{registration.Port}).");
                return;
            }
            catch (Exception ex) when (attempt < 30 && !cancellationToken.IsCancellationRequested)
            {
                Console.WriteLine($"[DW] Consul indisponibil (incercarea {attempt}): {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try { await _consul.Agent.ServiceDeregister(_settings.ServiceId, cancellationToken); }
        catch { /* la oprire ignoram erorile */ }
    }
}
