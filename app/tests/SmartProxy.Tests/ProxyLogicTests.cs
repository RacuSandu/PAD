using System.Text.Json;
using Microsoft.AspNetCore.Http;
using SmartProxy;

namespace SmartProxy.Tests;

// Teste unitare pentru logica proxy-ului care nu depinde de retea (circuit breaker, cheia de cache, serializarea cozii)
[Trait("Category", "Unit")]
public class CircuitBreakerTests
{
    [Fact]
    public void New_circuit_is_closed_and_allows_requests()
    {
        var breakers = new CircuitBreakerRegistry();

        Assert.Equal("closed", breakers.State("dw1"));
        Assert.True(breakers.AllowRequest("dw1"));
    }

    [Fact]
    public void Three_failures_open_the_circuit()
    {
        var breakers = new CircuitBreakerRegistry();

        breakers.RecordFailure("dw1");
        breakers.RecordFailure("dw1");
        Assert.Equal("closed", breakers.State("dw1"));

        breakers.RecordFailure("dw1");

        Assert.Equal("open", breakers.State("dw1"));
        Assert.False(breakers.AllowRequest("dw1"));
    }

    [Fact]
    public void Success_resets_the_failure_count()
    {
        var breakers = new CircuitBreakerRegistry();

        breakers.RecordFailure("dw1");
        breakers.RecordFailure("dw1");
        breakers.RecordSuccess("dw1");
        breakers.RecordFailure("dw1");
        breakers.RecordFailure("dw1");

        Assert.Equal("closed", breakers.State("dw1"));
    }

    [Fact]
    public void Circuits_are_independent_per_instance()
    {
        var breakers = new CircuitBreakerRegistry();

        for (int i = 0; i < 3; i++) breakers.RecordFailure("dw1");

        Assert.Equal("open", breakers.State("dw1"));
        Assert.Equal("closed", breakers.State("dw2"));
        Assert.True(breakers.AllowRequest("dw2"));
    }
}

[Trait("Category", "Unit")]
public class CacheKeyTests
{
    private static HttpRequest Request(string path, string query, string? accept = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.QueryString = new QueryString(query);
        if (accept != null) context.Request.Headers.Accept = accept;
        return context.Request;
    }

    [Fact]
    public void Json_and_xml_get_different_cache_keys()
    {
        string json = ProxyHandler.BuildCacheKey(Request("/employee", "?id=1", "application/json"));
        string xml = ProxyHandler.BuildCacheKey(Request("/employee", "?id=1", "application/xml"));

        Assert.EndsWith("|json", json);
        Assert.EndsWith("|xml", xml);
        Assert.NotEqual(json, xml);
    }

    [Fact]
    public void Format_parameter_overrides_the_accept_header()
    {
        string key = ProxyHandler.BuildCacheKey(Request("/employee", "?id=1&format=xml", "application/json"));

        Assert.EndsWith("|xml", key);
    }

    [Fact]
    public void Different_parameters_get_different_keys()
    {
        string a = ProxyHandler.BuildCacheKey(Request("/employee", "?id=1"));
        string b = ProxyHandler.BuildCacheKey(Request("/employee", "?id=2"));

        Assert.NotEqual(a, b);
    }
}

[Trait("Category", "Unit")]
public class PendingWriteTests
{
    [Fact]
    public void Pending_write_survives_a_json_round_trip()
    {
        var write = new PendingWrite("PUT", "/employee", "{\"id\":1}", "application/json", "application/json",
            new DateTime(2026, 11, 25, 10, 0, 0, DateTimeKind.Utc));

        string json = JsonSerializer.Serialize(write);
        PendingWrite? restored = JsonSerializer.Deserialize<PendingWrite>(json);

        Assert.Equal(write, restored);
    }
}
