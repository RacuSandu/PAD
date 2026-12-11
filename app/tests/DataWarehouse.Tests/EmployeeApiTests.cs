using System.Net;
using System.Net.Http.Json;
using System.Text;
using DataWarehouse.Data;
using DataWarehouse.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DataWarehouse.Tests;

// Fabrica de aplicatie pentru teste: porneste adevaratul pipeline HTTP al DW, dar cu stratul de date in memorie
public class DwFactory : WebApplicationFactory<Program>
{
    static DwFactory()
    {
        // Program.cs sare peste Cassandra si Consul cand PAD_TESTING=true
        Environment.SetEnvironmentVariable("PAD_TESTING", "true");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
            services.AddSingleton<IEmployeeRepository>(new InMemoryEmployeeRepository()));
    }
}

// Teste de integrare: cereri HTTP reale catre nodul DW (controller + negociere JSON/XML + validare)
[Trait("Category", "Integration")]
public class EmployeeApiTests : IClassFixture<DwFactory>
{
    private readonly HttpClient _client;

    public EmployeeApiTests(DwFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Get_existing_employee_returns_json()
    {
        HttpResponseMessage response = await _client.GetAsync("/employee?id=1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("json", response.Content.Headers.ContentType!.MediaType);
        Employee? employee = await response.Content.ReadFromJsonAsync<Employee>();
        Assert.Equal("Angajat 1", employee!.Name);
    }

    [Fact]
    public async Task Get_with_accept_xml_returns_xml()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/employee?id=1");
        request.Headers.Add("Accept", "application/xml");

        HttpResponseMessage response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("xml", response.Content.Headers.ContentType!.MediaType);
        Assert.Contains("<employee", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Get_with_format_parameter_returns_xml()
    {
        HttpResponseMessage response = await _client.GetAsync("/employee?id=2&format=xml");

        Assert.Contains("xml", response.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Get_unknown_employee_returns_404()
    {
        HttpResponseMessage response = await _client.GetAsync("/employee?id=999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Get_with_invalid_id_returns_400()
    {
        HttpResponseMessage response = await _client.GetAsync("/employee?id=-5");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Get_list_applies_offset_and_limit()
    {
        EmployeeList? list = await _client.GetFromJsonAsync<EmployeeList>("/employees?offset=1&limit=2");

        Assert.Equal(2, list!.Items.Count);
        Assert.True(list.Total >= 5);   // testele de scriere pot adauga angajati in aceeasi instanta
        Assert.Equal(2, list.Items[0].Id);
    }

    [Fact]
    public async Task Put_new_employee_returns_201_then_200_when_replaced()
    {
        var employee = new Employee { Id = 100, Name = "Test", Salary = 1500 };

        HttpResponseMessage first = await _client.PutAsJsonAsync("/employee", employee);
        HttpResponseMessage second = await _client.PutAsJsonAsync("/employee", employee);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.NotNull(first.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task Put_without_name_returns_400()
    {
        HttpResponseMessage response = await _client.PutAsJsonAsync("/employee", new Employee { Id = 101, Name = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Put_accepts_xml_body()
    {
        var content = new StringContent(
            "<employee><Id>102</Id><Name>Test XML</Name><Salary>1600</Salary></employee>",
            Encoding.UTF8, "application/xml");

        HttpResponseMessage response = await _client.PutAsync("/employee", content);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Post_changes_only_the_given_fields()
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync("/employee?id=3", new { salary = 9999 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Employee? employee = await response.Content.ReadFromJsonAsync<Employee>();
        Assert.Equal(9999, employee!.Salary);
        Assert.Equal("Angajat 3", employee.Name);   // restul ramane neschimbat
    }

    [Fact]
    public async Task Post_unknown_employee_returns_404()
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync("/employee?id=999", new { salary = 1 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Write_uses_the_timestamp_sent_by_the_proxy()
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/employee")
        {
            Content = JsonContent.Create(new Employee { Id = 103, Name = "Replicat", Salary = 10 })
        };
        request.Headers.Add("X-Timestamp", "2030-06-15T12:00:00.0000000Z");

        HttpResponseMessage response = await _client.SendAsync(request);

        Employee? employee = await response.Content.ReadFromJsonAsync<Employee>();
        Assert.Equal(2030, employee!.UpdatedAt.Year);
    }

    [Fact]
    public async Task Update_endpoint_returns_304_when_nothing_changed()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/update/employees");
        // 2100: un alt test scrie un angajat cu X-Timestamp in 2030 in aceeasi baza in memorie, deci data trebuie sa fie dupa el
        request.Headers.Add("If-Modified-Since", new DateTime(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc).ToString("R"));

        HttpResponseMessage response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
    }

    [Fact]
    public async Task Health_returns_ok_and_served_by_header()
    {
        HttpResponseMessage response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("X-Served-By"));
    }

    [Fact]
    public async Task Root_is_not_served_by_dw_node()
    {
        // Interfata web este pe SmartProxy; nodul DW expune doar API-ul de date
        HttpResponseMessage response = await _client.GetAsync("/");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
