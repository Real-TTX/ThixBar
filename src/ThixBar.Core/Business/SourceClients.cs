using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>A source that did not answer as expected: the words for the widget's tooltip (no secret in them).</summary>
public sealed class SourceException(string message) : Exception(message);

/// <summary>
/// Home Assistant's REST API (<c>/api/…</c> with a long-lived access token): states of entities, all states, calling a service.
/// </summary>
internal static class HomeAssistantClient
{
    public static async Task<JsonElement> StateAsync(Connection connection, string token, string entity, CancellationToken cancellationToken) =>
        await GetJsonAsync(connection, token, $"/api/states/{Uri.EscapeDataString(entity)}", cancellationToken, notFound: $"Die Entität {entity} gibt es in Home Assistant nicht.");

    /// <summary>Every state (a large home has thousands of entities: up to 16 MB).</summary>
    public static async Task<JsonElement> StatesAsync(Connection connection, string token, CancellationToken cancellationToken) =>
        await GetJsonAsync(connection, token, "/api/states", cancellationToken, maxBody: 16 * 1024 * 1024);

    /// <summary>Calls a service ("light.toggle") for an entity (or without one).</summary>
    public static Task CallServiceAsync(Connection connection, string token, string service, string entity, CancellationToken cancellationToken) =>
        CallServiceAsync(connection, token, service, entity.Length > 0 ? new Dictionary<string, object?> { ["entity_id"] = entity } : [], cancellationToken);

    /// <summary>Calls a service ("light.turn_on") with its data ({"entity_id": "light.kueche", "brightness_pct": 40}).</summary>
    public static async Task CallServiceAsync(Connection connection, string token, string service, IReadOnlyDictionary<string, object?> data, CancellationToken cancellationToken)
    {
        if (token.Length == 0)
        {
            throw new SourceException($"Für „{connection.Name}“ ist auf diesem Computer kein Zugriffstoken gespeichert (Datenquellen › bearbeiten).");
        }

        var dot = service.IndexOf('.');
        var body = JsonSerializer.Serialize(data);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{connection.Url}/api/services/{service[..dot]}/{service[(dot + 1)..]}")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Send(connection, request, cancellationToken);
        await EnsureSuccessAsync(response, null);
    }

    /// <summary>Renders a template of Home Assistant (POST /api/template): the rooms, the entities of a room.</summary>
    public static async Task<string> RenderTemplateAsync(Connection connection, string token, string template, CancellationToken cancellationToken)
    {
        if (token.Length == 0)
        {
            throw new SourceException($"Für „{connection.Name}“ ist auf diesem Computer kein Zugriffstoken gespeichert (Datenquellen › bearbeiten).");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{connection.Url}/api/template")
        {
            Content = new StringContent(JsonSerializer.Serialize(new Dictionary<string, string> { ["template"] = template }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Send(connection, request, cancellationToken);
        await EnsureSuccessAsync(response, null);
        return await SourceHttp.ReadTextAsync(response, cancellationToken);
    }

    /// <summary>The test of the data source form: the version and the number of entities.</summary>
    public static async Task<string> TestAsync(Connection connection, string token, CancellationToken cancellationToken)
    {
        var config = await GetJsonAsync(connection, token, "/api/config", cancellationToken);
        var states = await StatesAsync(connection, token, cancellationToken);
        var version = config.TryGetProperty("version", out var value) ? value.GetString() : "?";
        var location = config.TryGetProperty("location_name", out var name) ? name.GetString() : "";
        return $"Verbunden mit {(string.IsNullOrEmpty(location) ? "Home Assistant" : location)} · Home Assistant {version} · {states.GetArrayLength()} Entitäten";
    }

    private static async Task<JsonElement> GetJsonAsync(Connection connection, string token, string path, CancellationToken cancellationToken, string? notFound = null, int maxBody = SourceHttp.MaxBody)
    {
        if (token.Length == 0)
        {
            throw new SourceException($"Für „{connection.Name}“ ist auf diesem Computer kein Zugriffstoken gespeichert (Datenquellen › bearbeiten).");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, connection.Url + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Send(connection, request, cancellationToken);
        await EnsureSuccessAsync(response, notFound);
        return await SourceHttp.ReadJsonAsync(response, cancellationToken, maxBody);
    }

    private static Task<HttpResponseMessage> Send(Connection connection, HttpRequestMessage request, CancellationToken cancellationToken) =>
        SourceHttp.SendAsync(HttpClients.Shared(connection.AllowInvalidCertificate), request, connection.Name, cancellationToken);

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, string? notFound)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        throw response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new SourceException("Home Assistant lehnt das Zugriffstoken ab (abgelaufen oder gelöscht?)."),
            HttpStatusCode.NotFound when notFound is not null => new SourceException(notFound),
            _ => new SourceException($"Home Assistant antwortet {(int)response.StatusCode} {await SourceHttp.ShortBodyAsync(response)}".Trim()),
        };
    }
}

/// <summary>
/// The session of a UniFi console: the cookies and the CSRF token after signing in (UniFi OS: <c>/api/auth/login</c>, classic Network application:
/// <c>/api/login</c>), or an API key. One session per data source, kept while it works; signed in again once when it expired.
/// </summary>
internal sealed class UniFiSession : IDisposable
{
    private static readonly ConcurrentDictionary<Guid, UniFiSession> Sessions = new();

    private readonly CookieContainer _cookies = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    private UniFiSession(Connection connection)
    {
        Connection = connection;
        Client = HttpClients.WithCookies(connection.AllowInvalidCertificate, _cookies);
    }

    public Connection Connection { get; }

    public HttpClient Client { get; }

    public string CsrfToken { get; set; } = "";

    public bool IsSignedIn { get; set; }

    public SemaphoreSlim Gate => _gate;

    /// <summary>The session of a data source (a new one when the data source changed).</summary>
    public static UniFiSession For(Connection connection)
    {
        var session = Sessions.GetOrAdd(connection.Id, _ => new UniFiSession(connection));
        if (session.Connection == connection)
        {
            return session;
        }

        Forget(connection.Id);
        return Sessions.GetOrAdd(connection.Id, _ => new UniFiSession(connection));
    }

    public static void Forget(Guid id)
    {
        if (Sessions.TryRemove(id, out var session))
        {
            session.Dispose();
        }
    }

    public void Dispose()
    {
        Client.Dispose();
        _gate.Dispose();
    }
}

/// <summary>
/// The UniFi Network application (on a UniFi OS console under <c>/proxy/network</c>, or classic on port 8443): the health of the site
/// (<c>stat/health</c>: WAN throughput, status, latency, the clients of LAN and Wi-Fi).
/// </summary>
internal static class UniFiClient
{
    /// <summary>The subsystems of stat/health ("wan", "www", "lan", "wlan" …) by name.</summary>
    public static async Task<Dictionary<string, JsonElement>> HealthAsync(Connection connection, string secret, CancellationToken cancellationToken)
    {
        var data = await GetDataAsync(connection, secret, $"/api/s/{connection.Site}/stat/health", cancellationToken);
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var subsystem in data.EnumerateArray())
        {
            if (subsystem.TryGetProperty("subsystem", out var name) && name.GetString() is { } key)
            {
                result[key] = subsystem;
            }
        }

        return result;
    }

    public static async Task<string> TestAsync(Connection connection, string secret, CancellationToken cancellationToken)
    {
        var health = await HealthAsync(connection, secret, cancellationToken);
        var wan = health.TryGetValue("wan", out var element) && element.TryGetProperty("status", out var status) ? status.GetString() : null;
        return $"Verbunden mit UniFi Network · Standort {connection.Site} · {health.Count} Bereiche{(wan is null ? "" : $" · WAN {wan}")}";
    }

    private static async Task<JsonElement> GetDataAsync(Connection connection, string secret, string path, CancellationToken cancellationToken)
    {
        if (secret.Length == 0)
        {
            throw new SourceException($"Für „{connection.Name}“ ist auf diesem Computer kein {(connection.UniFiAuth == UniFiAuth.ApiKey ? "API-Schlüssel" : "Passwort")} gespeichert (Datenquellen › bearbeiten).");
        }

        var session = UniFiSession.For(connection);
        await session.Gate.WaitAsync(cancellationToken);
        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (connection.UniFiAuth == UniFiAuth.Password && !session.IsSignedIn)
                {
                    await SignInAsync(session, secret, cancellationToken);
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, Address(connection, path));
                AddAuthentication(session, request, secret);
                using var response = await SourceHttp.SendAsync(session.Client, request, connection.Name, cancellationToken);
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    if (connection.UniFiAuth == UniFiAuth.ApiKey)
                    {
                        throw new SourceException("Die Konsole lehnt den API-Schlüssel ab.");
                    }

                    session.IsSignedIn = false;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new SourceException($"Die Konsole antwortet {(int)response.StatusCode} {await SourceHttp.ShortBodyAsync(response)}".Trim());
                }

                TakeCsrf(session, response);
                var json = await SourceHttp.ReadJsonAsync(response, cancellationToken);
                if (json.TryGetProperty("meta", out var meta) && meta.TryGetProperty("rc", out var rc) && rc.GetString() != "ok")
                {
                    var message = meta.TryGetProperty("msg", out var msg) ? msg.GetString() : rc.GetString();
                    throw new SourceException($"Die Konsole meldet: {message}");
                }

                return json.TryGetProperty("data", out var data) ? data : json;
            }

            throw new SourceException("Die Konsole lehnt die Anmeldung ab.");
        }
        finally
        {
            session.Gate.Release();
        }
    }

    private static async Task SignInAsync(UniFiSession session, string password, CancellationToken cancellationToken)
    {
        var connection = session.Connection;
        var path = connection.IsUniFiOs ? "/api/auth/login" : "/api/login";
        var body = JsonSerializer.Serialize(new Dictionary<string, object> { ["username"] = connection.UserName, ["password"] = password, ["remember"] = true });
        using var request = new HttpRequestMessage(HttpMethod.Post, connection.Url + path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        using var response = await SourceHttp.SendAsync(session.Client, request, connection.Name, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest)
        {
            throw new SourceException("Benutzer oder Passwort der Konsole stimmen nicht (ein lokales Konto ohne Zwei-Faktor-Anmeldung verwenden).");
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new SourceException(connection.IsUniFiOs
                ? "Keine UniFi-OS-Konsole unter dieser Adresse – ist es eine klassische Network-Anwendung (Port 8443)?"
                : "Keine Network-Anwendung unter dieser Adresse – ist es eine UniFi-OS-Konsole?");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new SourceException($"Die Anmeldung an der Konsole schlug fehl ({(int)response.StatusCode}).");
        }

        TakeCsrf(session, response);
        session.IsSignedIn = true;
    }

    private static void TakeCsrf(UniFiSession session, HttpResponseMessage response)
    {
        foreach (var name in new[] { "X-Updated-CSRF-Token", "X-CSRF-Token" })
        {
            if (response.Headers.TryGetValues(name, out var values) && values.FirstOrDefault() is { Length: > 0 } token)
            {
                session.CsrfToken = token;
                return;
            }
        }
    }

    private static void AddAuthentication(UniFiSession session, HttpRequestMessage request, string secret)
    {
        if (session.Connection.UniFiAuth == UniFiAuth.ApiKey)
        {
            request.Headers.TryAddWithoutValidation("X-API-KEY", secret);
        }
        else if (session.CsrfToken.Length > 0)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", session.CsrfToken);
        }
    }

    private static string Address(Connection connection, string path) => connection.IsUniFiOs ? $"{connection.Url}/proxy/network{path}" : connection.Url + path;
}

/// <summary>Web services: a GET with an optional secret header; the answer as text and, when it is JSON, as a document.</summary>
internal static class WebClient
{
    public static async Task<(string Body, string MediaType)> GetAsync(string url, string headerName, string secret, bool allowInvalidCertificate, string name,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (headerName.Length > 0 && secret.Length > 0)
        {
            request.Headers.TryAddWithoutValidation(headerName, secret);
        }

        request.Headers.Accept.ParseAdd("application/json, text/plain;q=0.9, */*;q=0.5");
        using var response = await SourceHttp.SendAsync(HttpClients.Shared(allowInvalidCertificate), request, name, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new SourceException(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? $"Der Dienst lehnt den Zugriff ab ({(int)response.StatusCode})."
                : $"Der Dienst antwortet {(int)response.StatusCode} {await SourceHttp.ShortBodyAsync(response)}".Trim());
        }

        var body = await SourceHttp.ReadTextAsync(response, cancellationToken);
        return (body, response.Content.Headers.ContentType?.MediaType ?? "");
    }

    public static async Task<string> TestAsync(Connection connection, string secret, CancellationToken cancellationToken)
    {
        var (body, mediaType) = await GetAsync(connection.Url, connection.HeaderName, secret, connection.AllowInvalidCertificate, connection.Name, cancellationToken);
        return $"Der Dienst antwortet ({(mediaType.Length > 0 ? mediaType : "ohne Typ")}, {body.Length:N0} Zeichen).";
    }
}

/// <summary>What every source client shares: sending with readable errors, reading at most 2 MB, short bodies for messages.</summary>
internal static class SourceHttp
{
    public const int MaxBody = 2 * 1024 * 1024;

    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request, string name, CancellationToken cancellationToken)
    {
        AccessPolicy.EnsureNetworkAllowed();
        try
        {
            return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SourceException($"„{name}“ antwortet nicht (nach {HttpClients.Timeout.TotalSeconds:0} Sekunden).");
        }
        catch (HttpRequestException exception)
        {
            var reason = exception.InnerException is System.Security.Authentication.AuthenticationException
                ? "Das Zertifikat ist nicht vertrauenswürdig (selbst signiert? Dann „Selbst signiertes Zertifikat erlauben“ einschalten)."
                : exception.HttpRequestError switch
                {
                    HttpRequestError.NameResolutionError => "Der Name der Adresse ist unbekannt.",
                    HttpRequestError.ConnectionError => "Keine Verbindung zur Adresse.",
                    HttpRequestError.SecureConnectionError => "Keine sichere Verbindung möglich (Zertifikat?).",
                    _ => exception.Message,
                };
            throw new SourceException($"„{name}“ ist nicht erreichbar: {reason}");
        }
    }

    public static async Task<string> ReadTextAsync(HttpResponseMessage response, CancellationToken cancellationToken, int maxBody = MaxBody)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            memory.Write(buffer, 0, read);
            if (memory.Length > maxBody)
            {
                throw new SourceException($"Die Antwort ist zu groß (mehr als {maxBody / 1024 / 1024} MB).");
            }
        }

        return Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
    }

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken, int maxBody = MaxBody)
    {
        var text = await ReadTextAsync(response, cancellationToken, maxBody);
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new SourceException("Die Antwort ist kein JSON.");
        }
    }

    public static async Task<string> ShortBodyAsync(HttpResponseMessage response)
    {
        try
        {
            var text = (await response.Content.ReadAsStringAsync()).Trim().ReplaceLineEndings(" ");
            return text.Length > 120 ? $"({text[..120]}…)" : text.Length > 0 ? $"({text})" : "";
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            return "";
        }
    }
}
