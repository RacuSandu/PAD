using Cassandra;
using DataWarehouse.Models;

namespace DataWarehouse.Data;

// Nivelul "Data" din schema din enunt: singurul loc care vorbeste cu baza de date.
// Datele stau in Cassandra, care gestioneaza singura accesul concurent si replicarea;
// nodul DW nu pastreaza stare proprie (e "stateless"), deci pot rula mai multe noduri DW identice.
public class EmployeeRepository : IEmployeeRepository
{
    private readonly Cassandra.ISession _session;
    private readonly PreparedStatement _select;
    private readonly PreparedStatement _selectAll;
    private readonly PreparedStatement _insert;

    public EmployeeRepository(Cassandra.ISession session, string keyspace)
    {
        _session = session;
        _select = session.Prepare(
            $"SELECT id, name, job_title, department, salary, updated_at FROM {keyspace}.employees WHERE id = ?");
        _selectAll = session.Prepare(
            $"SELECT id, name, job_title, department, salary, updated_at FROM {keyspace}.employees");
        // INSERT in Cassandra = "upsert": creeaza randul sau il suprascrie
        _insert = session.Prepare(
            $"INSERT INTO {keyspace}.employees (id, name, job_title, department, salary, updated_at) VALUES (?, ?, ?, ?, ?, ?)");
    }

    public async Task<Employee?> GetAsync(int id)
    {
        RowSet rows = await _session.ExecuteAsync(_select.Bind(id));
        Row? row = rows.FirstOrDefault();
        return row == null ? null : Map(row);
    }

    // Cassandra nu are OFFSET, deci paginarea se face in memorie (suficient pentru volumul de laborator).
    public async Task<(List<Employee> Items, int Total)> ListAsync(int offset, int limit)
    {
        List<Employee> all = await GetAllAsync();
        List<Employee> page = all.OrderBy(e => e.Id).Skip(offset).Take(limit).ToList();
        return (page, all.Count);
    }

    // true = angajat nou (creat), false = angajat existent (inlocuit).
    // timestampUtc vine de la proxy: toate instantele primesc aceeasi ora pentru aceeasi scriere,
    // deci copiile din bazele de date separate raman identice.
    public async Task<bool> UpsertAsync(Employee employee, DateTime timestampUtc)
    {
        bool existed = await GetAsync(employee.Id) != null;
        employee.UpdatedAt = timestampUtc;
        await WriteAsync(employee);
        return !existed;
    }

    // Modificare partiala: se schimba doar campurile nenule din update. null = angajatul nu exista.
    public async Task<Employee?> UpdateAsync(int id, EmployeeUpdate update, DateTime timestampUtc)
    {
        Employee? employee = await GetAsync(id);
        if (employee == null) return null;

        if (update.Name != null) employee.Name = update.Name;
        if (update.JobTitle != null) employee.JobTitle = update.JobTitle;
        if (update.Department != null) employee.Department = update.Department;
        if (update.Salary != null) employee.Salary = update.Salary.Value;
        employee.UpdatedAt = timestampUtc;

        await WriteAsync(employee);
        return employee;
    }

    // Pentru "pull-request": angajatii modificati dupa un moment dat
    public async Task<List<Employee>> ModifiedSinceAsync(DateTime sinceUtc)
    {
        List<Employee> all = await GetAllAsync();
        return all.Where(e => e.UpdatedAt > sinceUtc).OrderBy(e => e.Id).ToList();
    }

    // Verificare de sanatate: baza de date a acestui nod raspunde (cel mult 1 secunda)?
    public async Task<bool> PingAsync()
    {
        try
        {
            Task query = _session.ExecuteAsync(new SimpleStatement("SELECT release_version FROM system.local"));
            Task finished = await Task.WhenAny(query, Task.Delay(TimeSpan.FromSeconds(1)));
            if (finished != query) return false;
            await query;   // daca a esuat, arunca exceptia
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> AnyAsync()
    {
        RowSet rows = await _session.ExecuteAsync(_selectAll.Bind());
        return rows.FirstOrDefault() != null;
    }

    private async Task<List<Employee>> GetAllAsync()
    {
        RowSet rows = await _session.ExecuteAsync(_selectAll.Bind());
        return rows.Select(Map).ToList();
    }

    private Task WriteAsync(Employee e) =>
        _session.ExecuteAsync(_insert.Bind(
            e.Id, e.Name, e.JobTitle, e.Department, e.Salary,
            new DateTimeOffset(DateTime.SpecifyKind(e.UpdatedAt, DateTimeKind.Utc))));

    private static Employee Map(Row row) => new()
    {
        Id = row.GetValue<int>("id"),
        Name = row.GetValue<string>("name") ?? "",
        JobTitle = row.GetValue<string>("job_title") ?? "",
        Department = row.GetValue<string>("department") ?? "",
        Salary = row.IsNull("salary") ? 0 : row.GetValue<double>("salary"),
        UpdatedAt = row.IsNull("updated_at") ? DateTime.MinValue : row.GetValue<DateTimeOffset>("updated_at").UtcDateTime
    };
}

// Date de test, incarcate o singura data (cand tabela e goala) ca sa ai ce cere prin proxy
public static class SampleData
{
    public static async Task SeedIfEmptyAsync(EmployeeRepository repository)
    {
        if (await repository.AnyAsync()) return;

        var samples = new (int Id, string Name, string Job, string Dept, double Salary)[]
        {
            (1, "Ana Popescu", "Software Engineer", "IT", 2800),
            (2, "Ion Rusu", "Network Administrator", "IT", 2500),
            (3, "Maria Ceban", "Accountant", "Finance", 2200),
            (4, "Vasile Munteanu", "Project Manager", "Management", 3500),
            (5, "Elena Lungu", "QA Engineer", "IT", 2400),
            (6, "Andrei Cojocaru", "Data Analyst", "Analytics", 2700),
            (7, "Irina Moraru", "HR Specialist", "HR", 2100),
            (8, "Dan Sandu", "DevOps Engineer", "IT", 3000),
            (9, "Olga Bivol", "Designer", "Marketing", 2300),
            (10, "Nicolae Gutu", "Support Specialist", "Support", 1900),
        };

        foreach (var s in samples)
        {
            await repository.UpsertAsync(new Employee
            {
                Id = s.Id, Name = s.Name, JobTitle = s.Job, Department = s.Dept, Salary = s.Salary
            }, DateTime.UtcNow);
        }

        Console.WriteLine($"[DW] Date de test incarcate: {samples.Length} angajati.");
    }
}
