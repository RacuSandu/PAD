# Aplicația (proiectul Nr. 2): data warehouse + smart proxy

Sistem distribuit pentru laboratorul PAD „Web proxy": un client citește și scrie date prin HTTP (JSON sau XML),
dar vorbește doar cu un **smart proxy**, care face caching, load balancing și replicare.

```
client ──► smart-proxy :8080 ──► dw1 ──► db1 (Cassandra)      fiecare DW are baza lui, separată fizic
              │   GET: Round-Robin   dw2 ──► db2 (Cassandra)
              │   PUT/POST: toate    dw3 ──► db3 (Cassandra)
              ├──► Consul (descoperirea instanțelor DW + health check)
              └──► Redis (master + 2 replici): cache, evidența clienților, coada de scrieri
```

## Rulare locală

Necesită Docker Desktop (minimum 6 GB RAM pentru Docker).

```bash
cd app
docker compose up --build        # prima dată 3-6 minute (pornesc 3 baze Cassandra)
scripts/populate.ps1             # sau scripts/populate.sh: încarcă 10 angajați prin proxy
scripts/demo.ps1                 # demonstrația: JSON/XML, cache, Round-Robin, PUT/POST, pull-request
scripts/replication-demo.ps1     # opresc o bază, scriu, o pornesc: scrierile ajung la ea singure
```

Interfața Consul: <http://localhost:8500>. Starea proxy-ului: <http://localhost:8080/proxy/stats>.

## Teste

```bash
dotnet test tests/DataWarehouse.Tests    # 7 unitare + 15 de integrare (fără Cassandra)
dotnet test tests/SmartProxy.Tests       # 8 unitare: circuit breaker, cheia de cache, serializarea cozii
dotnet test tests/DataWarehouse.Tests --filter "Category=Unit"         # doar cele unitare
dotnet test tests/DataWarehouse.Tests --filter "Category=Integration"  # doar cele de integrare

Total: 15 teste unitare și 15 de integrare. Cele unitare apelează clasele direct (controller, circuit breaker, cache key);
cele de integrare pornesc pipeline-ul HTTP real prin `WebApplicationFactory`.

## Interfața web
După `docker compose up --build`, deschide http://localhost:8080/ : listă paginată de angajați (JSON/XML), formulare PUT/POST,
nodul DW care a servit cererea (`X-Served-By`), HIT/MISS din cache și starea instanțelor (se actualizează la 3 secunde).
```

## API (prin proxy)

| Metodă | Cale | Ce face |
| :--- | :--- | :--- |
| GET | `/employee?id=1` | un angajat (200 / 404) |
| GET | `/employees?offset=1&limit=4` | listă paginată |
| PUT | `/employee` | creează sau înlocuiește (201 / 200); proxy-ul îl trimite pe toate nodurile |
| POST | `/employee?id=1` | modificare parțială (200 / 404) |
| GET | `/update/employees` | pull-request (`If-Modified-Since` sau `?since=`), 304 dacă nu s-a schimbat nimic |
| GET | `/proxy/stats`, `/proxy/clients` | starea proxy-ului (instanțe, circuit, coadă, cache) |

Formatul îl alege clientul: `Accept: application/xml` sau `?format=xml` (implicit JSON).
Antete în răspuns: `X-Served-By` (ce nod a răspuns), `X-Cache` (HIT, MISS, REFRESH, INVALIDATED).
