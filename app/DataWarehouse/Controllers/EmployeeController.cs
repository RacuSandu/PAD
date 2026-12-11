using System.Globalization;
using DataWarehouse.Data;
using DataWarehouse.Models;
using Microsoft.AspNetCore.Mvc;

namespace DataWarehouse.Controllers;

// "Controller" din schema din enunt: mapeaza cererile HTTP pe operatiile serviciului de date.
// ASP.NET Core trateaza fiecare cerere concurent (pe un fir din thread pool), deci cererile
// nu se blocheaza una pe alta. Formatul raspunsului (JSON/XML) e ales de client.
[ApiController]
public class EmployeeController : ControllerBase
{
    private const int DefaultLimit = 10;
    private const int MaxLimit = 100;

    private readonly IEmployeeRepository _repository;

    public EmployeeController(IEmployeeRepository repository) => _repository = repository;

    // GET /employee?id=1   -> un angajat
    [HttpGet("employee")]
    public async Task<IActionResult> GetOne([FromQuery] int id)
    {
        if (id <= 0) return BadRequest(new ApiError("Parametrul 'id' este obligatoriu si trebuie sa fie > 0."));

        Employee? employee = await _repository.GetAsync(id);
        return employee == null
            ? NotFound(new ApiError($"Angajatul cu id {id} nu exista."))
            : Ok(employee);
    }

    // GET /employees?offset=1&limit=4   -> lista paginata
    [HttpGet("employees")]
    public async Task<IActionResult> GetMany([FromQuery] int offset = 0, [FromQuery] int limit = DefaultLimit)
    {
        if (offset < 0) return BadRequest(new ApiError("'offset' nu poate fi negativ."));
        if (limit < 1 || limit > MaxLimit) return BadRequest(new ApiError($"'limit' trebuie sa fie intre 1 si {MaxLimit}."));

        (List<Employee> items, int total) = await _repository.ListAsync(offset, limit);
        return Ok(new EmployeeList { Offset = offset, Limit = limit, Total = total, Items = items });
    }

    // PUT /employee   (corp: angajatul complet)  -> nodurile sursa trimit datele la DW
    // 201 Created daca e nou (cu antetul Location), 200 OK daca a inlocuit unul existent
    [HttpPut("employee")]
    public async Task<IActionResult> Put([FromBody] Employee employee)
    {
        string? error = Validate(employee);
        if (error != null) return BadRequest(new ApiError(error));

        bool created = await _repository.UpsertAsync(employee, RequestTimestamp());
        return created
            ? Created($"/employee?id={employee.Id}", employee)
            : Ok(employee);
    }

    // POST /employee?id=1   (corp: doar campurile de modificat)
    [HttpPost("employee")]
    public async Task<IActionResult> Post([FromQuery] int id, [FromBody] EmployeeUpdate update)
    {
        if (id <= 0) return BadRequest(new ApiError("Parametrul 'id' este obligatoriu si trebuie sa fie > 0."));

        string? error = ValidateUpdate(update);
        if (error != null) return BadRequest(new ApiError(error));

        Employee? updated = await _repository.UpdateAsync(id, update, RequestTimestamp());
        return updated == null
            ? NotFound(new ApiError($"Angajatul cu id {id} nu exista."))
            : Ok(updated);
    }

    // GET /update/employees   (metoda "pull-request")
    // Nodul sursa intreaba periodic ce s-a schimbat: trimite antetul If-Modified-Since
    // (sau parametrul ?since=2026-11-25T10:00:00Z). 304 Not Modified daca nu exista modificari.
    [HttpGet("update/employees")]
    public async Task<IActionResult> GetUpdates([FromQuery] DateTime? since)
    {
        DateTime? sinceUtc = since?.ToUniversalTime();
        DateTimeOffset? header = Request.GetTypedHeaders().IfModifiedSince;
        if (sinceUtc == null && header != null) sinceUtc = header.Value.UtcDateTime;

        List<Employee> changed = await _repository.ModifiedSinceAsync(sinceUtc ?? DateTime.MinValue);

        if (changed.Count == 0 && sinceUtc != null)
            return StatusCode(StatusCodes.Status304NotModified);

        if (changed.Count > 0)
        {
            DateTime latest = changed.Max(e => e.UpdatedAt);
            Response.GetTypedHeaders().LastModified = new DateTimeOffset(DateTime.SpecifyKind(latest, DateTimeKind.Utc));
        }

        return Ok(new EmployeeList { Offset = 0, Limit = changed.Count, Total = changed.Count, Items = changed });
    }

    // GET /health   (verificat de Consul la fiecare secunda)
    // 200 doar daca BAZA DE DATE a acestui nod raspunde; altfel 503 si proxy-ul nu-i mai trimite cereri.
    [HttpGet("health")]
    public async Task<IActionResult> Health()
    {
        bool databaseUp = await _repository.PingAsync();
        return databaseUp
            ? Content("ok", "text/plain")
            : StatusCode(StatusCodes.Status503ServiceUnavailable, new ApiError("Baza de date a nodului nu raspunde."));
    }

    // Ora scrierii o stabileste proxy-ul (antetul X-Timestamp), ca toate copiile sa primeasca aceeasi valoare.
    // Fara antet (cerere directa la DW) folosim ora curenta.
    private DateTime RequestTimestamp()
    {
        if (Request.Headers.TryGetValue("X-Timestamp", out var value) &&
            DateTime.TryParse(value.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime parsed))
        {
            return parsed.Kind == DateTimeKind.Local
                ? parsed.ToUniversalTime()
                : DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
        }
        return DateTime.UtcNow;
    }

    // ------------------------------------------------------------------ validare

    private static string? Validate(Employee e)
    {
        if (e.Id <= 0) return "'Id' este obligatoriu si trebuie sa fie > 0.";
        if (string.IsNullOrWhiteSpace(e.Name)) return "'Name' este obligatoriu.";
        if (e.Name.Length > 100) return "'Name' este prea lung (max 100 de caractere).";
        if (e.JobTitle.Length > 100) return "'JobTitle' este prea lung (max 100 de caractere).";
        if (e.Department.Length > 100) return "'Department' este prea lung (max 100 de caractere).";
        if (e.Salary < 0) return "'Salary' nu poate fi negativ.";
        return null;
    }

    private static string? ValidateUpdate(EmployeeUpdate u)
    {
        if (u.Name == null && u.JobTitle == null && u.Department == null && u.Salary == null)
            return "Corpul trebuie sa contina cel putin un camp de modificat.";
        if (u.Name != null && (string.IsNullOrWhiteSpace(u.Name) || u.Name.Length > 100))
            return "'Name' trebuie sa fie nenul si de maxim 100 de caractere.";
        if (u.JobTitle is { Length: > 100 }) return "'JobTitle' este prea lung (max 100 de caractere).";
        if (u.Department is { Length: > 100 }) return "'Department' este prea lung (max 100 de caractere).";
        if (u.Salary < 0) return "'Salary' nu poate fi negativ.";
        return null;
    }
}
