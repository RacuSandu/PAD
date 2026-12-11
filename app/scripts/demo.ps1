# Demonstratie pentru Laboratorul 2 (PowerShell). Ruleaza dupa "docker compose up --build".
# Ruleaza INTAI scripts/populate.ps1 (incarca angajatii de test prin proxy).
# Foloseste curl.exe (inclus in Windows 10/11). Toate cererile trec prin proxy (portul 8080).
$base = "http://localhost:8080"

function Step($text) { Write-Host "`n=== $text ===" -ForegroundColor Cyan }

Step "1. GET /employee?id=1 in JSON - prima data MISS, a doua oara HIT (din cache)"
curl.exe -s -i "$base/employee?id=1"
curl.exe -s -i "$base/employee?id=1"

Step "2. Acelasi angajat, dar in XML (clientul alege formatul)"
curl.exe -s -i -H "Accept: application/xml" "$base/employee?id=1"
Write-Host "`n(sau cu parametrul ?format=xml)"
curl.exe -s "$base/employee?format=xml&id=1"

Step "3. Round-Robin: 6 cereri proaspete (no-cache) -> X-Served-By trebuie sa alterneze dw1, dw2, dw3"
1..6 | ForEach-Object {
    curl.exe -s -D - -o NUL -H "Cache-Control: no-cache" "$base/employee?id=2" | Select-String "X-Served-By"
}

Step "4. PUT /employee - nodurile sursa trimit un angajat nou (JSON) -> 201 Created"
$json = '{"id":11,"name":"Test Student","jobTitle":"Intern","department":"IT","salary":1500}'
$json | curl.exe -s -i -X PUT -H "Content-Type: application/json" --data-binary "@-" "$base/employee"

Step "5. PUT /employee in XML -> 201 Created"
$xml = '<employee><Id>12</Id><Name>Test XML</Name><JobTitle>Intern</JobTitle><Department>IT</Department><Salary>1600</Salary></employee>'
$xml | curl.exe -s -i -X PUT -H "Content-Type: application/xml" --data-binary "@-" "$base/employee"

Step "6. POST /employee?id=11 - modificare partiala (doar salary) -> 200 OK; cache-ul se invalideaza"
'{"salary":1800}' | curl.exe -s -i -X POST -H "Content-Type: application/json" --data-binary "@-" "$base/employee?id=11"
curl.exe -s "$base/employee?id=11"

Step "7. GET /employees?offset=1&limit=3 - lista paginata"
curl.exe -s "$base/employees?offset=1&limit=3"

Step "8. Pull-request: ce s-a modificat in ultimul minut? (apoi 304 Not Modified)"
$since = [DateTime]::UtcNow.AddMinutes(-1).ToString("o")
curl.exe -s "$base/update/employees?since=$since"
$future = (Get-Date).ToUniversalTime().AddDays(1).ToString("r")
Write-Host "`n--- cu If-Modified-Since in viitor -> 304:"
curl.exe -s -i -H "If-Modified-Since: $future" "$base/update/employees"

Step "9. Cerere invalida -> 400 / 404"
curl.exe -s -i "$base/employee?id=-5"
curl.exe -s -i "$base/employee?id=999"

Step "10. Starea proxy-ului: noduri, cache (hit/miss), Redis si clienti"
curl.exe -s "$base/proxy/stats"
Write-Host ""
curl.exe -s "$base/proxy/clients"
Write-Host ""
