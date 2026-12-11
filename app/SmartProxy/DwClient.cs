namespace SmartProxy;

// Trimite o cerere HTTP la o instanta DW. Un singur HttpClient pentru tot proxy-ul: pastreaza conexiuni
// keep-alive deschise spre instante (nu deschide o conexiune noua la fiecare cerere).
// Arunca exceptie la erori de retea / timeout; apelantii decid ce inseamna asta (circuit breaker, coada).
public class DwClient
{
    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AllowAutoRedirect = false,
        UseCookies = false
    })
    {
        Timeout = TimeSpan.FromSeconds(3)
    };

    public async Task<ForwardResult> SendAsync(
        DwInstance instance,
        string method,
        string pathAndQuery,
        IEnumerable<KeyValuePair<string, string>> headers,
        byte[]? body,
        string? contentType,
        CancellationToken ct)
    {
        using var message = new HttpRequestMessage(
            new HttpMethod(method),
            new Uri(instance.BaseUri, pathAndQuery.TrimStart('/')));

        foreach (var header in headers)
            message.Headers.TryAddWithoutValidation(header.Key, header.Value);

        if (body is { Length: > 0 })
        {
            message.Content = new ByteArrayContent(body);
            if (!string.IsNullOrEmpty(contentType))
                message.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        }

        using HttpResponseMessage response = await _http.SendAsync(message, ct);
        byte[] responseBody = await response.Content.ReadAsByteArrayAsync(ct);

        string node = response.Headers.TryGetValues("X-Served-By", out var values) ? values.First() : instance.Id;
        return new ForwardResult(
            (int)response.StatusCode,
            response.Content.Headers.ContentType?.ToString(),
            responseBody,
            node,
            response.Headers.Location?.ToString(),
            response.Content.Headers.LastModified?.ToString("R"));
    }
}
