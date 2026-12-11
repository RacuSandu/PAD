using System.Xml.Serialization;

namespace DataWarehouse.Models;

// Entitatea pastrata in data warehouse. Aceleasi clase se (de)serializeaza si in JSON, si in XML:
// formatul il alege clientul (antetul Accept sau parametrul ?format=xml|json).
[XmlRoot("employee")]
public class Employee
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string JobTitle { get; set; } = "";
    public string Department { get; set; } = "";
    public double Salary { get; set; }
    public DateTime UpdatedAt { get; set; }
}

// Corpul unui POST /employee?id=N: doar campurile trimise se modifica (null = nemodificat),
// ca in exemplul din enunt: POST /employee/?id=1  {"name":"value"}
[XmlRoot("employeeUpdate")]
public class EmployeeUpdate
{
    public string? Name { get; set; }
    public string? JobTitle { get; set; }
    public string? Department { get; set; }
    public double? Salary { get; set; }
}

// Raspunsul pentru liste (GET /employees?offset=&limit=, GET /update/employees)
[XmlRoot("employees")]
public class EmployeeList
{
    public int Offset { get; set; }
    public int Limit { get; set; }
    public int Total { get; set; }

    [XmlElement("employee")]
    public List<Employee> Items { get; set; } = new();
}

// Corp standard pentru erori (tot negociat: JSON sau XML)
[XmlRoot("error")]
public class ApiError
{
    public string Message { get; set; } = "";

    public ApiError() { }
    public ApiError(string message) => Message = message;
}
