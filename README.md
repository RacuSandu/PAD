# Laborator 3 PAD — Aplicația în nori (cloud, CI/CD, IaC)

Sistemul din proiectul Nr. 2 (data warehouse + smart proxy + baze de date + cache) este mutat în cloud pe
**DigitalOcean**, cu **CI/CD în GitHub Actions**, **imagini Docker**, un **serviciu cloud gestionat** (Valkey/Redis)
și **infrastructură descrisă în cod (Terraform)**.

![Arhitectura](docs/architecture.png)

## Ce cere enunțul și ce s-a făcut

| Cerință din enunț | Punctaj | Stare | Unde |
| :--- | :--- | :--- | :--- |
| **Opțiunea 2 — migrarea proiectului în cloud** (instanțe virtuale, aplicațiile copiate și pornite, reverse proxy, diagramă) | 8 | făcut (cod și configurare gata; **tu o rulezi**) | `infra/`, `deploy/`, `docs/architecture.png` |
| **CI/CD** (teste, CI legat de Git, CD în cloud doar dacă testele trec) | +1 | făcut | `.github/workflows/ci-cd.yml`, `app/tests/` |
| **Servicii cloud** (înlocuirea unei dependențe cu un serviciu gestionat) | +1 | făcut: Redis propriu → **Managed Valkey** | `infra/terraform/main.tf` |
| **Automatizarea provizionării** (IaC) | +1 | făcut: **Terraform** + cloud-init | `infra/terraform/` |
| **Containere în loc de instanțe virtuale** | +1 | **parțial**: serviciile sunt împachetate în imagini Docker și rulează în containere, dar nu pe un *serviciu cloud de containere* (Kubernetes/Fargate/ACI), cum cere enunțul | vezi „Sarcina cu containere" mai jos |

Enunțul spune că fiecare sarcină adițională adaugă +1 la nota din sarcina de bază și că doar Opțiunea 2 se combină cu ele.
Cu Opțiunea 2 (8) și trei sarcini adiționale ajungi la 11; ca să fii sigur cum se calculează maximul, întreabă profesorul.

## Alegerile făcute

- **DigitalOcean**: pachetul GitHub Students oferă credit pentru el, iar mașinile virtuale (droplets), rețeaua privată,
  firewall-ul și bazele de date gestionate se descriu simplu în Terraform. (Enunțul acceptă și AWS EC2 sau Azure VM.)
- **3 mașini virtuale**: `edge` (reverse proxy + Consul) și 2 mașini DW, fiecare cu baza ei Cassandra, separată fizic.
  Enunțul cere între 2 și M mașini; `dw_count` (implicit 2) se poate mări.
- **Cache gestionat**: Redis-ul din proiectul 2 (cache, evidența clienților, coada de scrieri) este înlocuit de
  **Managed Valkey** (compatibil Redis). Se schimbă doar șirul de conectare (`REDIS_CONNECTION`), nu codul.
  Dacă serviciul gestionat nu e disponibil, `use_managed_cache = false` pornește Redis într-un container pe `edge`.
- **Bazele Cassandra rămân în containere** pe mașinile DW: DigitalOcean nu oferă Cassandra gestionat.
- **Reverse proxy-ul** cerut de Opțiunea 2 este Smart Proxy-ul din proiectul 2, pe portul 80 al mașinii `edge`.

## Structura repozitoriului

```
├── app/                    aplicația (proiectul 2): DataWarehouse, SmartProxy, teste, docker-compose local
├── deploy/                 ce rulează pe mașinile din cloud
│   ├── edge/docker-compose.yml      proxy + Consul
│   ├── dw/docker-compose.yml        nod DW + baza lui Cassandra
│   └── scripts/remote-deploy.sh     folosit de CD ca să instaleze o versiune nouă
├── infra/terraform/        infrastructura ca cod (VPC, firewall, mașini, Valkey, cloud-init)
├── .github/workflows/      CI/CD (build, teste, imagini Docker, deploy)
└── docs/                   diagrama arhitecturii (PNG, SVG, Mermaid)
```

## Ce nu am putut face sau verifica (important)

1. **Nu am rulat nimic**: în mediul meu nu există .NET, Docker, Terraform sau acces la DigitalOcean/GitHub. Am verificat
   doar sintaxa YAML și HCL și am generat diagrama. Prima rulare poate scoate mici erori (build, versiuni de pachete,
   un nume de atribut Terraform); trimite-mi mesajul de eroare și le corectez.
2. **Conturile și credențialele sunt ale tale**: GitHub Students Pack, cont DigitalOcean cu token API, cheie SSH,
   repozitoriu GitHub, secretele pipeline-ului.
3. **Valkey gestionat**: motorul și versiunea (`cache_engine = "valkey"`, `cache_version = "8"`) trebuie să existe la
   DigitalOcean în regiunea ta. Dacă `terraform apply` se plânge de ele, verifică în documentația DigitalOcean sau
   folosește `use_managed_cache = false`.
4. **Sarcina cu containere** (serviciu cloud de containere) nu e implementată; vezi mai jos ce ai de făcut.

## Pașii tăi, în ordine

### 0. Pregătire (o singură dată)

1. Obține **GitHub Students Pack**: <https://education.github.com/pack> (cont GitHub + dovada de student).
2. Din pachet activează creditul **DigitalOcean** și creează contul.
3. Instalează: **Git**, **Terraform** (≥ 1.5), **Docker Desktop** (pentru testul local), **.NET 8 SDK** (pentru teste locale).
4. Generează o cheie SSH (dacă nu ai): `ssh-keygen -t ed25519` (apasă Enter la întrebări). Se creează
   `~/.ssh/id_ed25519` (privată) și `~/.ssh/id_ed25519.pub` (publică). Pe Windows `~` este `C:\Users\<tu>`.

### 1. Test local (recomandat înainte de cloud)

```bash
cd app
dotnet test tests/DataWarehouse.Tests
dotnet test tests/SmartProxy.Tests
docker compose up --build        # 3-6 minute prima dată
```
Apoi deschide **http://localhost:8080/** (interfața web a aplicației), rulează `scripts/populate.ps1` și `scripts/demo.ps1`. Detalii în `app/README.md`.
Teste: 15 unitare + 15 de integrare (etichetate cu `Category=Unit` / `Category=Integration`).

### 2. Repozitoriul GitHub și CI

1. Creează pe GitHub un repozitoriu nou (privat sau public), numit de exemplu `pad-cloud`.
2. În folderul acestui proiect:
   ```bash
   git init
   git add .
   git commit -m "Laborator 3: sistem PAD in cloud"
   git branch -M main
   git remote add origin https://github.com/<utilizatorul-tau>/pad-cloud.git
   git push -u origin main
   ```
3. În GitHub, fila **Actions**: rulează workflow-ul „CI/CD". Jobul **Build si teste** trebuie să fie verde.
   Jobul **Publica imaginile Docker** trimite imaginile în `ghcr.io/<utilizator>/pad-datawarehouse` și `pad-smartproxy`.
   Jobul **Instaleaza in cloud** va fi omis acum (nu există încă secrete) — este normal.
4. Dacă un test pică, citește logul și trimite-mi-l.

### 3. Imaginile Docker accesibile din cloud

GitHub → profilul tău → **Packages** → pentru fiecare din cele două imagini: **Package settings** →
**Change visibility → Public**. (Alternativ, pentru imagini private, setezi `ghcr_user` și `ghcr_token` în Terraform.)

### 4. Infrastructura cu Terraform

1. În DigitalOcean: **API → Generate New Token** (cu drepturi de citire și scriere). Copiază token-ul.
2. Setează-l ca variabilă de mediu (nu în fișiere):
   - PowerShell: `$env:TF_VAR_do_token = "<token>"`
   - bash: `export TF_VAR_do_token="<token>"`
3. ```bash
   cd infra/terraform
   cp terraform.tfvars.example terraform.tfvars      # apoi editează: github_owner = "utilizatorul-tau-cu-litere-mici"
   terraform init
   terraform plan
   terraform apply        # scrie "yes"
   ```
4. Așteaptă 5-10 minute: mașinile își instalează Docker, descarcă imaginile și pornesc serviciile (cloud-init).
   Baza Cassandra are nevoie de 1-2 minute ca să pornească.
5. ```bash
   terraform output
   curl http://<edge_public_ip>/proxy/stats
   ```
   În `loadBalancer.instances` trebuie să apară `dw1` și `dw2` cu `healthy: true`.
6. Încarcă datele de test: `app/scripts/populate.ps1 http://<edge_public_ip>`, apoi
   `curl http://<edge_public_ip>/employee?id=1` și `curl "http://<edge_public_ip>/employee?id=1&format=xml"`.

### 5. Livrarea continuă (CD)

1. În GitHub: **Settings → Secrets and variables → Actions → New repository secret**, trei secrete:

   | Secret | Valoare |
   | :--- | :--- |
   | `EDGE_HOST` | `terraform output -raw edge_public_ip` |
   | `DW_PRIVATE_IPS` | `terraform output -raw dw_private_ips` (adrese separate prin spațiu) |
   | `DEPLOY_SSH_PRIVATE_KEY` | conținutul întreg al fișierului `~/.ssh/id_ed25519` (cheia **privată**, cu liniile BEGIN/END) |

2. Fă o modificare mică (de exemplu un comentariu în `app/DataWarehouse/Program.cs`), `git commit`, `git push`.
3. În **Actions**: build → teste → imagini → **instalare în cloud** (DW-urile pe rând, apoi proxy-ul) → smoke test.
   CD-ul rulează doar dacă build-ul și testele au trecut.

### 6. Demonstrația pentru profesor

1. Diagrama (`docs/architecture.png`) și consola DigitalOcean (3 droplets, VPC, firewall, Managed Valkey).
2. `curl` către IP-ul public: JSON și XML, `X-Cache: MISS` apoi `HIT`, `X-Served-By` alternând (`Cache-Control: no-cache`).
3. Bazele separate: `ssh root@<edge_ip>`, apoi `ssh root@<ip-privat-dw1 din terraform output> 'docker exec $(docker ps -qf name=db) cqlsh -e "SELECT count(*) FROM pad.employees"'`.
4. Cădere: pe `dw1` rulezi `docker stop` pe containerul `dw`; sistemul răspunde în continuare; scrie un angajat nou; apoi
   `docker start` — scrierea ajunge singură pe `dw1` (vezi `pendingWrites` în `/proxy/stats`).
5. CI/CD: arată o rulare verde în Actions și o modificare care ajunge singură în cloud.
6. IaC: `terraform destroy`, apoi `terraform apply` — mediul se reconstruiește identic (scenariul „disaster recovery" din enunț).

### 7. Curățenie (ca să nu consumi creditul)

```bash
cd infra/terraform
terraform destroy      # scrie "yes"
```
Costul orientativ cât rulează: 1 mașină de 2 GB + 2 mașini de 4 GB + Valkey de 1 GB ≈ 0,15 USD pe oră. Un weekend de
lucru înseamnă câțiva dolari din creditul studentesc; șterge totul după prezentare.

## Depanare

| Simptom | Cauză probabilă | Ce faci |
| :--- | :--- | :--- |
| `terraform apply`: eroare la `engine`/`version` pentru baza de date | motorul sau versiunea nu există în regiune | verifică opțiunile în documentația DigitalOcean sau pune `use_managed_cache = false` |
| `proxy/stats` nu arată nicio instanță DW | DW-urile încă pornesc sau nu pot descărca imaginile | așteaptă; pe mașină: `ssh root@<ip>` apoi `cd /opt/app && docker compose logs` |
| `denied` / `unauthorized` la `docker pull` | imaginile sunt private | fă pachetele publice sau setează `ghcr_user` și `ghcr_token` |
| Jobul deploy e omis | secretele nu sunt setate | vezi pasul 5 |
| Jobul deploy: `Permission denied (publickey)` | cheia privată greșită sau incompletă în secret | copiază fișierul întreg, inclusiv liniile BEGIN/END |
| DW repornește în buclă | baza lui Cassandra nu e gata sau lipsește memorie | `docker compose logs db`; folosește `dw_size` de 4 GB |
| `502`/`503` de la proxy | nicio instanță DW sănătoasă | `/proxy/stats`, apoi logurile DW-urilor |

## Sarcina cu containere (opțională, +1)

Serviciile sunt deja în imagini Docker (`app/*/Dockerfile`), publicate în `ghcr.io`. Enunțul cere în plus ca ele să
ruleze pe **un serviciu cloud pentru containere**. Cea mai apropiată cale la DigitalOcean este **DigitalOcean
Kubernetes (DOKS)**: creezi un cluster, scrii manifeste `Deployment` + `Service` pentru DW și proxy, iar bazele de
date ar trebui mutate pe volume (`StatefulSet`) sau pe un serviciu gestionat. E o lucrare separată, mare, pe care
n-am putut-o verifica fără acces la cloud, deci nu am inclus-o pe jumătate. Dacă vrei, o pot pregăti ca extensie.

## Securitate (note pentru prezentare)

- Din exterior este deschis doar portul 80 al mașinii `edge`; DW-urile, Consul și baza gestionată sunt doar în rețeaua privată.
- SSH se face doar cu cheie (nu cu parolă); mașinile DW se ating doar prin `edge` (bastion).
- Token-ul DigitalOcean și parolele nu intră în Git (`.gitignore`); starea Terraform (`terraform.tfstate`) conține secrete: nu o publica.
- Pentru producție reală: SSH restrâns la adrese cunoscute (`ssh_allowed_cidrs`), HTTPS pe proxy, Consul cu ACL, utilizator non-root.

## GitHub Pages si blocarea push-ului daca testele pica

**Pages (frontend static).** `.github/workflows/pages.yml` ia `app/SmartProxy/wwwroot/index.html`, adauga `site/mock-api.js`
(date simulate in browser, fiindca Pages nu poate rula backend) si publica rezultatul la `https://<utilizator>.github.io/<repo>/`.
O singura data: GitHub -> Settings -> Pages -> Source: **GitHub Actions**.
Verificare: schimba titlul din `index.html`, `git commit`, `git push`; dupa 1-2 minute (tab-ul Actions) schimbarea apare pe Pages.

**Teste inainte de push (local).** O singura data, in folderul proiectului: `git config core.hooksPath .githooks`.
Apoi `git push` ruleaza intai testele (hook-ul `.githooks/pre-push`); daca un test pica, push-ul este oprit.

**Teste in GitHub.** Jobul `deploy` din `pages.yml` are `needs: test`: daca testele pica, nimic nu se publica.
