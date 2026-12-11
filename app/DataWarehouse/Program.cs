using Consul;
using DataWarehouse.Data;
using DataWarehouse.Discovery;

var builder = WebApplication.CreateBuilder(args);

// In testele automate (PAD_TESTING=true) nu exista Cassandra si Consul: testele inlocuiesc
// IEmployeeRepository cu o varianta in memorie.
bool isTesting = Environment.GetEnvironmentVariable("PAD_TESTING") == "true";

if (!isTesting)
{
    // ---------- Baza de date PROPRIE a acestui nod: conectare la Cassandra (cu reincercari) + schema ----------
    // Fiecare nod DW are propria baza de date, separata fizic (alt container, alt volum, in cloud alta masina).
    // Copiile de rezerva sunt bazele celorlalte noduri: proxy-ul trimite fiecare scriere tuturor nodurilor.
    CassandraSettings settings = CassandraSettings.FromEnvironment();
    Cassandra.ISession session = await CassandraBootstrap.ConnectAsync(settings);
    await CassandraBootstrap.EnsureSchemaAsync(session, settings);

    var repository = new EmployeeRepository(session, settings.Keyspace);
    if (settings.RunMigrations && settings.SeedData)
        await SampleData.SeedIfEmptyAsync(repository);

    builder.Services.AddSingleton<IEmployeeRepository>(repository);

    // Service discovery: nodul se inregistreaza singur in Consul (cu verificare de sanatate pe /health)
    builder.Services.AddSingleton(ServiceDiscoverySettings.FromEnvironment());
    builder.Services.AddSingleton<IConsulClient>(sp =>
    {
        ServiceDiscoverySettings discovery = sp.GetRequiredService<ServiceDiscoverySettings>();
        return new ConsulClient(config => config.Address = new Uri(discovery.ConsulAddress));
    });
    builder.Services.AddHostedService<ConsulRegistrationService>();
}

// JSON implicit + XML: clientul alege formatul prin antetul Accept (application/json | application/xml)
// si trimite corpuri in oricare din formate prin Content-Type.
builder.Services.AddControllers().AddXmlSerializerFormatters();

var app = builder.Build();

string nodeName = Environment.GetEnvironmentVariable("NODE_NAME") ?? Environment.MachineName;

// Daca baza de date a acestui nod nu raspunde, intoarcem 503 (nu 500): proxy-ul intelege ca nodul e indisponibil,
// retine scrierea in coada si o retrimite cand nodul revine.
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (Cassandra.DriverException ex)
    {
        Console.WriteLine($"[DW] Baza de date indisponibila ({ex.GetType().Name}).");
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("{\"message\":\"Baza de date a acestui nod nu raspunde.\"}");
        }
    }
});

// Varianta simpla pentru browser/curl: ?format=xml sau ?format=json suprascrie antetul Accept
app.Use(async (context, next) =>
{
    string format = context.Request.Query["format"].ToString();
    if (format.Equals("xml", StringComparison.OrdinalIgnoreCase))
        context.Request.Headers.Accept = "application/xml";
    else if (format.Equals("json", StringComparison.OrdinalIgnoreCase))
        context.Request.Headers.Accept = "application/json";

    await next();
});

// Fiecare raspuns spune ce nod DW l-a produs (util ca sa vezi load balancing-ul in actiune)
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Served-By"] = nodeName;
    await next();
});

app.MapControllers();

Console.WriteLine($"[DW] Nodul '{nodeName}' porneste.");
app.Run();

// Necesar pentru WebApplicationFactory<Program> in testele de integrare
public partial class Program { }
