using DataWarehouse.Controllers;
using DataWarehouse.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace DataWarehouse.Tests;

// Teste UNITARE: controller-ul este creat direct, cu stratul de date in memorie, fara server HTTP.
[Trait("Category", "Unit")]
public class EmployeeControllerTests
{
    private static EmployeeController Create() => new(new InMemoryEmployeeRepository())
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
    };

    private static Employee Valid(int id) => new()
    {
        Id = id, Name = "Test", JobTitle = "Dev", Department = "IT", Salary = 1500
    };

    [Fact]
    public async Task GetOne_with_invalid_id_returns_bad_request()
        => Assert.IsType<BadRequestObjectResult>(await Create().GetOne(0));

    [Fact]
    public async Task GetOne_unknown_id_returns_not_found()
        => Assert.IsType<NotFoundObjectResult>(await Create().GetOne(9999));

    [Fact]
    public async Task GetOne_existing_returns_ok_with_employee()
    {
        var ok = Assert.IsType<OkObjectResult>(await Create().GetOne(1));
        Assert.Equal(1, Assert.IsType<Employee>(ok.Value).Id);
    }

    [Fact]
    public async Task GetMany_with_limit_over_maximum_returns_bad_request()
        => Assert.IsType<BadRequestObjectResult>(await Create().GetMany(0, 1000));

    [Fact]
    public async Task Put_new_employee_returns_created_with_location()
    {
        var created = Assert.IsType<CreatedResult>(await Create().Put(Valid(200)));
        Assert.Equal("/employee?id=200", created.Location);
    }

    [Fact]
    public async Task Put_existing_employee_returns_ok()
        => Assert.IsType<OkObjectResult>(await Create().Put(Valid(1)));

    [Fact]
    public async Task Post_unknown_employee_returns_not_found()
        => Assert.IsType<NotFoundObjectResult>(await Create().Post(9999, new EmployeeUpdate { Name = "X" }));
}
