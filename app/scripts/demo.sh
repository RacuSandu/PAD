#!/usr/bin/env bash
# Ruleaza INTAI scripts/populate.sh (incarca angajatii de test prin proxy).
# Demonstratie pentru Laboratorul 2 (Linux / macOS / Git Bash). Ruleaza dupa "docker compose up --build".
BASE="http://localhost:8080"
step() { printf '\n=== %s ===\n' "$1"; }

step "1. GET /employee?id=1 - MISS apoi HIT"
curl -s -i "$BASE/employee?id=1"; echo
curl -s -i "$BASE/employee?id=1"; echo

step "2. Acelasi angajat in XML"
curl -s -i -H "Accept: application/xml" "$BASE/employee?id=1"; echo
curl -s "$BASE/employee?format=xml&id=1"; echo

step "3. Round-Robin: 6 cereri proaspete -> X-Served-By alterneaza"
for i in 1 2 3 4 5 6; do
  curl -s -D - -o /dev/null -H "Cache-Control: no-cache" "$BASE/employee?id=2" | grep -i x-served-by
done

step "4. PUT /employee (JSON) -> 201"
curl -s -i -X PUT -H "Content-Type: application/json" \
  -d '{"id":11,"name":"Test Student","jobTitle":"Intern","department":"IT","salary":1500}' "$BASE/employee"; echo

step "5. PUT /employee (XML) -> 201"
curl -s -i -X PUT -H "Content-Type: application/xml" \
  -d '<employee><Id>12</Id><Name>Test XML</Name><JobTitle>Intern</JobTitle><Department>IT</Department><Salary>1600</Salary></employee>' "$BASE/employee"; echo

step "6. POST /employee?id=11 - modificare partiala"
curl -s -i -X POST -H "Content-Type: application/json" -d '{"salary":1800}' "$BASE/employee?id=11"; echo
curl -s "$BASE/employee?id=11"; echo

step "7. GET /employees?offset=1&limit=3"
curl -s "$BASE/employees?offset=1&limit=3"; echo

step "8. Pull-request si 304"
curl -s "$BASE/update/employees?since=$(date -u -d '-1 minute' +%Y-%m-%dT%H:%M:%SZ 2>/dev/null || date -u -v-1M +%Y-%m-%dT%H:%M:%SZ)"; echo
curl -s -i -H "If-Modified-Since: $(date -u -d '+1 day' '+%a, %d %b %Y %H:%M:%S GMT' 2>/dev/null || date -u -v+1d '+%a, %d %b %Y %H:%M:%S GMT')" "$BASE/update/employees"; echo

step "9. Cereri invalide"
curl -s -i "$BASE/employee?id=-5"; echo
curl -s -i "$BASE/employee?id=999"; echo

step "10. Starea proxy-ului"
curl -s "$BASE/proxy/stats"; echo
curl -s "$BASE/proxy/clients"; echo
