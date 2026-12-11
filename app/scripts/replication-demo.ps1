# Demonstratie: baze de date SEPARATE, replicare prin proxy, coada si reluare (replay) dupa cadere.
# Mediu local: docker compose up (containerele db1, db2, db3). Ruleaza dupa populate.ps1.
$base = "http://localhost:8080"
function Step($t) { Write-Host "`n=== $t ===" -ForegroundColor Cyan }
function Rows($db) { docker exec $db cqlsh -e "SELECT id, name, salary FROM pad.employees" 2>&1 | Select-String "^\s*(2[0-9]|1[0-9]|[0-9])\s*\|" }
function Count($db) { (docker exec $db cqlsh -e "SELECT count(*) FROM pad.employees" 2>&1 | Select-String "^\s*\d+\s*$").ToString().Trim() }

Step "1. Fiecare DW are baza lui, cu acelasi continut (copii una pentru alta)"
"db1", "db2", "db3" | ForEach-Object { Write-Host "$_ : $(Count $_) angajati" }

Step "2. PUT prin proxy (id=21): ajunge in TOATE bazele"
'{"id":21,"name":"Replicat 21","jobTitle":"Test","department":"IT","salary":2000}' |
  curl.exe -s -i -X PUT -H "Content-Type: application/json" --data-binary "@-" "$base/employee" | Select-String "HTTP/"
"db1", "db2", "db3" | ForEach-Object { Write-Host "$_ :"; docker exec $_ cqlsh -e "SELECT id, name FROM pad.employees WHERE id = 21" }

Step "3. Opresc baza db2 (docker stop db2)"
docker stop db2
Start-Sleep -Seconds 4

Step "4. PUT id=22 cat timp db2 e oprita: clientul primeste tot 201, scrierea ajunge in db1 si db3, iar pentru dw2 intra in coada"
'{"id":22,"name":"Scris cat db2 era oprita","jobTitle":"Test","department":"IT","salary":2100}' |
  curl.exe -s -i -X PUT -H "Content-Type: application/json" --data-binary "@-" "$base/employee" | Select-String "HTTP/"
curl.exe -s "$base/proxy/stats"
Write-Host "`n(uita-te la pendingWrites pentru dw2)"

Step "5. Pornesc db2 la loc (docker start db2). Cassandra are nevoie de 1-2 minute; ReplayService retrimite singur scrierea"
docker start db2
$deadline = (Get-Date).AddMinutes(4)
do {
    Start-Sleep -Seconds 5
    $stats = curl.exe -s "$base/proxy/stats" | ConvertFrom-Json
    $dw2 = $stats.loadBalancer.instances | Where-Object { $_.id -eq "dw2" }
    Write-Host ("dw2: healthy={0}, pendingWrites={1}" -f $dw2.healthy, $dw2.pendingWrites)
} while (((-not $dw2.healthy) -or $dw2.pendingWrites -gt 0) -and (Get-Date) -lt $deadline)

Step "6. Verific: db2 are acum si angajatul 22 scris cat timp era oprita"
docker exec db2 cqlsh -e "SELECT id, name FROM pad.employees WHERE id = 22"
