# Arhitectura sistemului în cloud

Diagrama completă: [`architecture.png`](architecture.png) (vectorial: [`architecture.svg`](architecture.svg)).

```mermaid
flowchart LR
    client([Client<br/>browser / curl])

    subgraph DO["DigitalOcean — VPC privat 10.20.0.0/24"]
        subgraph edge["Droplet edge (port 80 public)"]
            proxy["Smart Proxy<br/>cache · Round-Robin · circuit breaker<br/>replicare scrieri · coadă de reluare"]
            consul["Consul :8500<br/>descoperirea instanțelor"]
        end
        subgraph dw1["Droplet dw1"]
            dwa["Data Warehouse :8080"] --> dba[("Cassandra<br/>baza proprie")]
        end
        subgraph dw2["Droplet dw2"]
            dwb["Data Warehouse :8080"] --> dbb[("Cassandra<br/>baza proprie")]
        end
        valkey[("Managed Valkey (Redis)<br/>serviciu cloud gestionat")]
    end

    gh["GitHub: repozitoriu + Actions (CI/CD)"]
    ghcr[("ghcr.io<br/>imagini Docker")]
    tf["Terraform (IaC)"]

    client -- "HTTP :80" --> proxy
    proxy -- "GET: Round-Robin<br/>PUT/POST: toate nodurile" --> dwa
    proxy -- "HTTP :8080" --> dwb
    proxy -- "TLS" --> valkey
    dwa -. "înregistrare + /health" .-> consul
    dwb -. "înregistrare + /health" .-> consul
    gh -- "build, teste, push" --> ghcr
    gh -. "deploy SSH" .-> edge
    ghcr -. "docker pull" .-> dw1
    ghcr -. "docker pull" .-> dw2
    tf -. "terraform apply" .-> DO
```

## Instanțele virtuale (cerința „Opțiunea 2”)

Enunțul permite între 2 și M instanțe virtuale, unde M este numărul instanțelor fiecărui serviciu din proiect
(proxy, DW-uri, baze de date, cache). Sistemul folosește **3 mașini virtuale** (`dw_count = 2` implicit):

| Mașină | Ce rulează | Acces |
| :--- | :--- | :--- |
| `edge` | Smart Proxy (reverse proxy) + Consul | portul 80 public, SSH |
| `dw1` | nod DW + baza lui Cassandra | doar rețeaua privată |
| `dw2` | nod DW + baza lui Cassandra | doar rețeaua privată |

La care se adaugă serviciul gestionat **Managed Valkey** (nu e mașină virtuală). Cu `dw_count = 3` sunt 4 mașini.

## Fluxul unei cereri

1. Clientul trimite o cerere la `http://<ip-edge>/…`; doar portul 80 al mașinii `edge` e deschis public.
2. **GET**: proxy-ul caută în cache (Redis/Valkey); dacă nu găsește, alege o instanță DW prin Round-Robin
   (instanțele căzute sau rămase în urmă sunt evitate) și salvează răspunsul în cache cu TTL.
3. **PUT/POST**: proxy-ul trimite scrierea **tuturor** instanțelor DW (fiecare are baza ei). Instanțele indisponibile
   primesc scrierea mai târziu din coada Redis (ReplayService), cu aceeași oră a scrierii.
4. Instanțele DW sunt descoperite prin **Consul**: fiecare se înregistrează singură la pornire, iar Consul verifică
   `/health` la fiecare secundă (health-ul include verificarea bazei ei de date).
