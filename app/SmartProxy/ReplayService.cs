namespace SmartProxy;

// Serviciu de fundal, la fiecare secunda:
//   1. reimprospateaza din Consul lista instantelor si starea lor;
//   2. pentru fiecare instanta SANATOASA cu scrieri ramase in coada, le retrimite in ordine, pana se goleste coada.
// Asa o instanta (sau baza ei de date) care a fost cazuta ajunge din nou identica cu celelalte.
public class ReplayService : BackgroundService
{
    private readonly InstanceRegistry _registry;
    private readonly WriteQueue _queue;
    private readonly WriteSyncService _sync;

    public ReplayService(InstanceRegistry registry, WriteQueue queue, WriteSyncService sync)
    {
        _registry = registry;
        _queue = queue;
        _sync = sync;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Console.WriteLine("[Proxy] ReplayService pornit: urmareste Consul si retrimite scrierile ramase in coada.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _registry.RefreshAsync(stoppingToken);

                foreach (DwInstance instance in _registry.Instances)
                    await ProcessAsync(instance, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Proxy] Eroare in ReplayService, continui: {ex.Message}");
            }

            try { await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ProcessAsync(DwInstance instance, CancellationToken ct)
    {
        // Acelasi lock ca la scrieri: cat timp golim coada, nicio scriere noua nu se strecoara pe instanta
        SemaphoreSlim gate = _registry.LockFor(instance.Id);
        await gate.WaitAsync(ct);
        try
        {
            await _queue.RefreshCountAsync(instance.Id);
            if (!instance.Healthy || _queue.Count(instance.Id) == 0) return;

            Console.WriteLine($"[Proxy] {instance.Id} e sanatos: retrimit {_queue.Count(instance.Id)} scrieri din coada...");

            while (true)
            {
                PendingWrite? write = await _queue.PeekAsync(instance.Id);
                if (write == null) break;

                Attempt attempt = await _sync.SendAsync(instance, write, null);
                if (attempt.Outcome == Outcome.Failed)
                {
                    Console.WriteLine($"[Proxy] Replay {write.Method} {write.PathAndQuery} pe {instance.Id} a esuat; reincerc mai tarziu.");
                    break;
                }

                await _queue.DequeueAsync(instance.Id);
                Console.WriteLine($"[Proxy] Replay {write.Method} {write.PathAndQuery} pe {instance.Id}: {attempt.Result?.Status} (ramase: {_queue.Count(instance.Id)}).");
            }
        }
        finally
        {
            gate.Release();
        }
    }
}
