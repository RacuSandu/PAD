using DataWarehouse.Models;

namespace DataWarehouse.Data;

// Contractul stratului de date. Controller-ul depinde de aceasta interfata, nu de Cassandra:
// in productie e implementata de EmployeeRepository (Cassandra), in teste de o varianta in memorie.
public interface IEmployeeRepository
{
    Task<Employee?> GetAsync(int id);
    Task<(List<Employee> Items, int Total)> ListAsync(int offset, int limit);
    Task<bool> UpsertAsync(Employee employee, DateTime timestampUtc);
    Task<Employee?> UpdateAsync(int id, EmployeeUpdate update, DateTime timestampUtc);
    Task<List<Employee>> ModifiedSinceAsync(DateTime sinceUtc);
    Task<bool> PingAsync();
}
