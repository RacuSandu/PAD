using System.Collections.Concurrent;
using DataWarehouse.Data;
using DataWarehouse.Models;

namespace DataWarehouse.Tests;

// Varianta in memorie a stratului de date, folosita in teste (fara Cassandra)
public class InMemoryEmployeeRepository : IEmployeeRepository
{
    private readonly ConcurrentDictionary<int, Employee> _items = new();

    public InMemoryEmployeeRepository()
    {
        for (int i = 1; i <= 5; i++)
        {
            _items[i] = new Employee
            {
                Id = i,
                Name = $"Angajat {i}",
                JobTitle = "Engineer",
                Department = "IT",
                Salary = 1000 + i,
                UpdatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            };
        }
    }

    public Task<Employee?> GetAsync(int id) =>
        Task.FromResult(_items.TryGetValue(id, out Employee? e) ? Clone(e) : null);

    public Task<(List<Employee> Items, int Total)> ListAsync(int offset, int limit)
    {
        List<Employee> all = _items.Values.OrderBy(e => e.Id).ToList();
        return Task.FromResult((all.Skip(offset).Take(limit).ToList(), all.Count));
    }

    public Task<bool> UpsertAsync(Employee employee, DateTime timestampUtc)
    {
        bool created = !_items.ContainsKey(employee.Id);
        employee.UpdatedAt = timestampUtc;
        _items[employee.Id] = Clone(employee);
        return Task.FromResult(created);
    }

    public Task<Employee?> UpdateAsync(int id, EmployeeUpdate update, DateTime timestampUtc)
    {
        if (!_items.TryGetValue(id, out Employee? e)) return Task.FromResult<Employee?>(null);

        Employee copy = Clone(e);
        if (update.Name != null) copy.Name = update.Name;
        if (update.JobTitle != null) copy.JobTitle = update.JobTitle;
        if (update.Department != null) copy.Department = update.Department;
        if (update.Salary != null) copy.Salary = update.Salary.Value;
        copy.UpdatedAt = timestampUtc;
        _items[id] = copy;
        return Task.FromResult<Employee?>(copy);
    }

    public Task<List<Employee>> ModifiedSinceAsync(DateTime sinceUtc) =>
        Task.FromResult(_items.Values.Where(e => e.UpdatedAt > sinceUtc).OrderBy(e => e.Id).ToList());

    public Task<bool> PingAsync() => Task.FromResult(true);

    private static Employee Clone(Employee e) => new()
    {
        Id = e.Id, Name = e.Name, JobTitle = e.JobTitle, Department = e.Department,
        Salary = e.Salary, UpdatedAt = e.UpdatedAt
    };
}
