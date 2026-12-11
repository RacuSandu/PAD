#!/usr/bin/env bash
# Incarca 10 angajati de test PRIN PROXY (care ii replica pe toate nodurile DW).
BASE="${1:-http://localhost:8080}"
put() {
  code=$(curl -s -o /dev/null -w '%{http_code}' -X PUT -H 'Content-Type: application/json' -d "$1" "$BASE/employee")
  echo "PUT /employee $1 -> $code"
}
put '{"id":1,"name":"Ana Popescu","jobTitle":"Software Engineer","department":"IT","salary":2800}'
put '{"id":2,"name":"Ion Rusu","jobTitle":"Network Administrator","department":"IT","salary":2500}'
put '{"id":3,"name":"Maria Ceban","jobTitle":"Accountant","department":"Finance","salary":2200}'
put '{"id":4,"name":"Vasile Munteanu","jobTitle":"Project Manager","department":"Management","salary":3500}'
put '{"id":5,"name":"Elena Lungu","jobTitle":"QA Engineer","department":"IT","salary":2400}'
put '{"id":6,"name":"Andrei Cojocaru","jobTitle":"Data Analyst","department":"Analytics","salary":2700}'
put '{"id":7,"name":"Irina Moraru","jobTitle":"HR Specialist","department":"HR","salary":2100}'
put '{"id":8,"name":"Dan Sandu","jobTitle":"DevOps Engineer","department":"IT","salary":3000}'
put '{"id":9,"name":"Olga Bivol","jobTitle":"Designer","department":"Marketing","salary":2300}'
put '{"id":10,"name":"Nicolae Gutu","jobTitle":"Support Specialist","department":"Support","salary":1900}'
