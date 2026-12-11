using System.Collections.Concurrent;

namespace SmartProxy;

// Circuit breaker per instanta DW:
//   CLOSED    - totul merge, cererile trec;
//   OPEN      - dupa 3 esecuri la rand nu mai trimitem nimic 10 secunde (nu pierdem timp pe un nod cazut);
//   HALF-OPEN - dupa pauza lasam sa treaca O SINGURA cerere de test: daca reuseste, circuitul se inchide.
public class CircuitBreakerRegistry
{
    private const int FailureThreshold = 3;
    private static readonly TimeSpan BreakDuration = TimeSpan.FromSeconds(10);

    private class Circuit
    {
        public readonly object Lock = new();
        public int Failures;
        public DateTime? OpenedAtUtc;
        public bool TrialInFlight;
    }

    private readonly ConcurrentDictionary<string, Circuit> _circuits = new();

    private Circuit Get(string id) => _circuits.GetOrAdd(id, _ => new Circuit());

    // true = putem trimite cererea
    public bool AllowRequest(string id)
    {
        Circuit c = Get(id);
        lock (c.Lock)
        {
            if (c.OpenedAtUtc is null) return true;
            if (DateTime.UtcNow - c.OpenedAtUtc < BreakDuration) return false;
            if (c.TrialInFlight) return false;
            c.TrialInFlight = true;
            Console.WriteLine($"[Proxy] Circuit {id}: HALF-OPEN, trimitem o cerere de test.");
            return true;
        }
    }

    public void RecordSuccess(string id)
    {
        Circuit c = Get(id);
        lock (c.Lock)
        {
            if (c.OpenedAtUtc != null)
                Console.WriteLine($"[Proxy] Circuit {id}: CLOSED, instanta a revenit.");
            c.Failures = 0;
            c.OpenedAtUtc = null;
            c.TrialInFlight = false;
        }
    }

    public void RecordFailure(string id)
    {
        Circuit c = Get(id);
        lock (c.Lock)
        {
            bool wasTrial = c.TrialInFlight;
            c.TrialInFlight = false;
            c.Failures++;
            if (wasTrial || c.Failures >= FailureThreshold)
            {
                c.OpenedAtUtc = DateTime.UtcNow;
                Console.WriteLine($"[Proxy] Circuit {id}: OPEN pentru {BreakDuration.TotalSeconds}s (esecuri: {c.Failures}).");
            }
        }
    }

    // Cererea a fost anulata de client: nu e vina instantei
    public void Release(string id)
    {
        Circuit c = Get(id);
        lock (c.Lock) { c.TrialInFlight = false; }
    }

    public string State(string id)
    {
        Circuit c = Get(id);
        lock (c.Lock)
        {
            if (c.OpenedAtUtc is null) return "closed";
            return DateTime.UtcNow - c.OpenedAtUtc < BreakDuration ? "open" : "half-open";
        }
    }
}
