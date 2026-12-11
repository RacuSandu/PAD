using Cassandra;

namespace DataWarehouse.Data;

// Setari citite din variabile de mediu (setate in docker-compose.yml)
public record CassandraSettings(
    string[] Hosts,
    string Keyspace,
    int ReplicationFactor,
    bool RunMigrations,
    bool SeedData,
    int MaxAttempts)
{
    public static CassandraSettings FromEnvironment() => new(
        Env("CASSANDRA_HOSTS", "localhost").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        Env("CASSANDRA_KEYSPACE", "pad"),
        int.Parse(Env("CASSANDRA_RF", "3")),
        bool.Parse(Env("RUN_MIGRATIONS", "false")),
        bool.Parse(Env("SEED_DATA", "false")),
        int.Parse(Env("CASSANDRA_MAX_ATTEMPTS", "60")));

    private static string Env(string key, string fallback) =>
        Environment.GetEnvironmentVariable(key) ?? fallback;
}

public static class CassandraBootstrap
{
    // Cassandra porneste lent in Docker (1-3 minute), asa ca incercam sa ne conectam pana reuseste.
    public static async Task<Cassandra.ISession> ConnectAsync(CassandraSettings settings)
    {
        // Fiecare nod DW are propria baza Cassandra cu un singur nod (RF=1), deci folosim ONE.
        // (Cu un cluster de 3 noduri, RF=3, am folosi QUORUM.)
        ConsistencyLevel consistency = settings.ReplicationFactor >= 3 ? ConsistencyLevel.Quorum : ConsistencyLevel.One;

        for (int attempt = 1; ; attempt++)
        {
            Cluster cluster = Cluster.Builder()
                .AddContactPoints(settings.Hosts)
                .WithQueryOptions(new QueryOptions().SetConsistencyLevel(consistency))
                .WithReconnectionPolicy(new ConstantReconnectionPolicy(2000))
                .Build();

            try
            {
                Cassandra.ISession session = await cluster.ConnectAsync();
                Console.WriteLine($"[DW] Conectat la Cassandra ({string.Join(", ", settings.Hosts)}), consistenta {consistency}.");
                return session;
            }
            catch (NoHostAvailableException) when (attempt < settings.MaxAttempts)
            {
                Console.WriteLine($"[DW] Cassandra nu e gata inca (incercarea {attempt}/{settings.MaxAttempts}); reincerc in 5 secunde...");
                cluster.Shutdown();
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }
    }

    // Un singur nod (RUN_MIGRATIONS=true) creeaza keyspace-ul si tabela; celelalte asteapta sa existe.
    // Evitam astfel crearea simultana a schemei din mai multe noduri.
    public static async Task EnsureSchemaAsync(Cassandra.ISession session, CassandraSettings settings)
    {
        string ks = settings.Keyspace;

        if (settings.RunMigrations)
        {
            // Fiecare nod DW isi creeaza schema in propria baza (RF=1: baza are un singur nod Cassandra).
            // Copiile de rezerva ale datelor sunt bazele celorlalte noduri DW (scrierile sunt replicate de proxy).
            await session.ExecuteAsync(new SimpleStatement(
                $"CREATE KEYSPACE IF NOT EXISTS {ks} WITH replication = {{'class': 'SimpleStrategy', 'replication_factor': {settings.ReplicationFactor}}}"));

            await session.ExecuteAsync(new SimpleStatement(
                $"CREATE TABLE IF NOT EXISTS {ks}.employees (" +
                "id int PRIMARY KEY, name text, job_title text, department text, salary double, updated_at timestamp)"));

            Console.WriteLine($"[DW] Schema pregatita: keyspace '{ks}', replication_factor {settings.ReplicationFactor}.");
            return;
        }

        for (int attempt = 1; attempt <= settings.MaxAttempts; attempt++)
        {
            try
            {
                await session.ExecuteAsync(new SimpleStatement($"SELECT id FROM {ks}.employees LIMIT 1"));
                return;
            }
            catch (InvalidQueryException)
            {
                Console.WriteLine("[DW] Astept ca schema sa fie creata de nodul principal...");
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }

        throw new InvalidOperationException("Schema Cassandra nu a aparut la timp.");
    }
}
