# Incarca 10 angajati de test PRIN PROXY (care ii replica pe toate nodurile DW).
$base = if ($args.Count -gt 0) { $args[0] } else { "http://localhost:8080" }

$samples = @(
  @{ id = 1;  name = "Ana Popescu";     jobTitle = "Software Engineer";    department = "IT";         salary = 2800 },
  @{ id = 2;  name = "Ion Rusu";        jobTitle = "Network Administrator"; department = "IT";        salary = 2500 },
  @{ id = 3;  name = "Maria Ceban";     jobTitle = "Accountant";           department = "Finance";    salary = 2200 },
  @{ id = 4;  name = "Vasile Munteanu"; jobTitle = "Project Manager";      department = "Management"; salary = 3500 },
  @{ id = 5;  name = "Elena Lungu";     jobTitle = "QA Engineer";          department = "IT";         salary = 2400 },
  @{ id = 6;  name = "Andrei Cojocaru"; jobTitle = "Data Analyst";         department = "Analytics";  salary = 2700 },
  @{ id = 7;  name = "Irina Moraru";    jobTitle = "HR Specialist";        department = "HR";         salary = 2100 },
  @{ id = 8;  name = "Dan Sandu";       jobTitle = "DevOps Engineer";      department = "IT";         salary = 3000 },
  @{ id = 9;  name = "Olga Bivol";      jobTitle = "Designer";             department = "Marketing";  salary = 2300 },
  @{ id = 10; name = "Nicolae Gutu";    jobTitle = "Support Specialist";   department = "Support";    salary = 1900 }
)

foreach ($e in $samples) {
    $json = $e | ConvertTo-Json -Compress
    $code = $json | curl.exe -s -o NUL -w "%{http_code}" -X PUT -H "Content-Type: application/json" --data-binary "@-" "$base/employee"
    Write-Host "PUT /employee id=$($e.id) -> $code"
}
