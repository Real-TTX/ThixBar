using System.Net;
using System.Text;
using MatCloud.Contract;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;
using ThixBar.Core.Platform;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ThixBar.Tests;

/// <summary>
/// Every test gets its own data folder, the values of a computer from the test (<see cref="SystemStats.ForTests"/>), every program answering what
/// the test says (<see cref="ProcessRunner.ForTests"/>), every web address answered by <see cref="Server"/> (no network), pings from the test, a
/// token store in memory and no machine policies. Nothing a test does touches the real settings, the Keychain, the registry, a browser or a program
/// (<see cref="FileSystemActions.ForTests"/>, <see cref="Ui.OpenExternalForTests"/>), and the widget engine starts empty.
/// </summary>
internal sealed class TestData : IDisposable
{
    public TestData()
    {
        Folder = Path.Combine(Path.GetTempPath(), "thixbar-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        WidgetEngine.ResetForTests();
        BarStore.Close();
        AppPaths.UseDirectoryForTests(Folder);
        SettingsStore.Reset();
        TokenStore.UseMemoryForTests(true);
        CloudHandoff.Folder = Path.Combine(Folder, "handoff"); // never the sign-in a real ThixLauncher left
        AccessPolicy.UsePolicyReaderForTests(_ => false);
        CloudClient.HandlerForTests = null;
        Ui.OpenExternalForTests = _ => { }; // never a real browser or folder
        FileSystemActions.ForTests = (action, target) => Actions.Add((action, target));
        SyncService.ResetForTests();
        ProcessRunner.ForTests = (file, arguments) =>
        {
            Programs.Add((file, arguments));
            return ProgramAnswer(file, arguments);
        };
        SystemStats.ForTests = new SystemStatsFake();
        HttpClients.HandlerForTests = Server;
        WidgetSources.PingForTests = _ => 12;
    }

    public string Folder { get; }

    /// <summary>The web addresses of the test (Home Assistant, UniFi, REST APIs).</summary>
    public FakeServer Server { get; } = new();

    /// <summary>What a program answers (file, arguments → result); by default "done" without output.</summary>
    public Func<string, IReadOnlyList<string>, ProcessResult> ProgramAnswer { get; set; } = (_, _) => new ProcessResult(0, "", "");

    /// <summary>The programs that were run (scripts: the interpreter and its arguments, the script file last).</summary>
    public List<(string File, IReadOnlyList<string> Arguments)> Programs { get; } = [];

    /// <summary>What the system would have done (open, start) with which address or program.</summary>
    public List<(string Action, string Target)> Actions { get; } = [];

    public void Dispose()
    {
        WidgetEngine.ResetForTests();
        SyncService.Stop();
        ProcessRunner.ForTests = null;
        SystemStats.ForTests = null;
        HttpClients.HandlerForTests = null;
        WidgetSources.PingForTests = null;
        BarStore.Close();
        CloudClient.HandlerForTests = null;
        Ui.OpenExternalForTests = null;
        FileSystemActions.ForTests = null;
        AccessPolicy.UsePolicyReaderForTests(null);
        TokenStore.UseMemoryForTests(false);
        CloudHandoff.Folder = CloudHandoff.DefaultFolder();
        SettingsStore.Reset();
        AppPaths.UseDirectoryForTests(null);
        AppClock.Pin(null);
        AppInfo.Pin(null);
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // a file still open by a failed test: the temp folder cleans itself
        }
    }

    /// <summary>A Home Assistant data source with its token.</summary>
    public Connection AddHomeAssistant(string name = "Zuhause") => ConnectionService.Create(new ConnectionInput
    {
        Name = name, Kind = ConnectionKind.HomeAssistant, Url = "http://ha.test:8123", Secret = FakeServer.HomeAssistantToken,
    });

    /// <summary>A UniFi console with a local account.</summary>
    public Connection AddUniFi(string name = "UDM Pro", UniFiAuth auth = UniFiAuth.Password) => ConnectionService.Create(new ConnectionInput
    {
        Name = name, Kind = ConnectionKind.UniFi, Url = "https://unifi.test", UserName = auth == UniFiAuth.Password ? FakeServer.UniFiUser : "",
        UniFiAuth = auth, Secret = auth == UniFiAuth.Password ? FakeServer.UniFiPassword : FakeServer.UniFiApiKey, AllowInvalidCertificate = true,
    });
}

/// <summary>The inputs of widgets the tests make: a name and its values (this computer, Home Assistant, UniFi, web, script, ping, clock).</summary>
internal static class Inputs
{
    /// <summary>A widget with its values (none given: the processor load).</summary>
    public static WidgetInput Widget(string name, params WidgetValue[] values) => new() { Name = name, Values = values.Length > 0 ? values : [Cpu()] };

    public static WidgetValue Cpu(ValueLook? look = null) => Computer(SystemMetric.CpuLoad, look: look);

    public static WidgetValue Computer(SystemMetric metric, string target = "", ValueLook? look = null, string label = "") =>
        new() { Label = label, Source = WidgetSource.System, System = new() { Metric = metric, Target = target }, Look = look ?? new() };

    public static WidgetValue HomeAssistant(Guid connection, HomeAssistantSourceOptions options, ValueLook? look = null, string label = "") =>
        new() { Label = label, Source = WidgetSource.HomeAssistant, HomeAssistant = options with { ConnectionId = connection }, Look = look ?? new() };

    public static WidgetValue Entity(Guid connection, string entity, ValueLook? look = null, string label = "") =>
        HomeAssistant(connection, new() { Mode = HomeAssistantMode.State, Entities = [entity] }, look, label);

    public static WidgetValue UniFi(Guid connection, UniFiMetric metric, ValueLook? look = null, string label = "") =>
        new() { Label = label, Source = WidgetSource.UniFi, UniFi = new() { ConnectionId = connection, Metric = metric }, Look = look ?? new() };

    public static WidgetValue Web(WebSourceOptions options, ValueLook? look = null, string label = "") =>
        new() { Label = label, Source = WidgetSource.Web, Web = options, Look = look ?? new() };

    public static WidgetValue Script(string code, ScriptShell shell = ScriptShell.PowerShell, ValueLook? look = null) =>
        new() { Source = WidgetSource.Script, Script = new() { Shell = shell, Code = code }, Look = look ?? new() };

    public static WidgetValue Ping(string host = "1.1.1.1", ValueLook? look = null) => new() { Source = WidgetSource.Ping, Ping = new() { Host = host }, Look = look ?? new() };

    public static WidgetValue Clock(string format, string zone) => new() { Source = WidgetSource.Clock, Clock = new() { Format = format, TimeZone = zone } };
}

/// <summary>
/// Home Assistant (http://ha.test:8123), a UniFi OS console (https://unifi.test: sign-in with cookie and CSRF token, or the API key) and a REST API
/// (https://api.test) in memory – the answers the tests read, and every request they got.
/// </summary>
internal sealed class FakeServer : HttpMessageHandler
{
    public const string HomeAssistantToken = "ha-token-123";
    public const string UniFiUser = "thixbar";
    public const string UniFiPassword = "unifi-geheim";
    public const string UniFiApiKey = "unifi-key-9";
    public const string ApiKey = "rest-key-7";

    private int _signIns;

    /// <summary>The requests (method, path and query, the headers that matter).</summary>
    public List<(string Method, string Path, string Authorization, string Body)> Requests { get; } = [];

    /// <summary>The states of Home Assistant (entity → state, unit).</summary>
    public Dictionary<string, (string State, string Unit, string Name)> States { get; } = new()
    {
        ["light.kueche"] = ("on", "", "Küche"),
        ["light.flur"] = ("on", "", "Flur"),
        ["light.bad"] = ("off", "", "Bad"),
        ["sensor.wohnzimmer_temperatur"] = ("21.5", "°C", "Wohnzimmer Temperatur"),
        ["sensor.buero_leistung"] = ("380", "W", "Büro Leistung"),
        ["sensor.tv_leistung"] = ("120.4", "W", "TV Leistung"),
        ["switch.kaffee"] = ("unavailable", "", "Kaffeemaschine"),
        ["light.wohnzimmer"] = ("on", "", "Wohnzimmer Licht"),
        ["climate.wohnzimmer"] = ("heat", "", "Heizung"),
        ["sensor.wohnzimmer_luftfeuchte"] = ("48", "%", "Luftfeuchte"),
    };

    /// <summary>More attributes of an entity (JSON members): a light's brightness, a thermostat's temperatures and modes, a sensor's class.</summary>
    public Dictionary<string, string> Attributes { get; } = new()
    {
        ["light.wohnzimmer"] = "\"brightness\":153,\"supported_color_modes\":[\"brightness\"]",
        ["climate.wohnzimmer"] = "\"current_temperature\":21.5,\"temperature\":22,\"min_temp\":7,\"max_temp\":30,\"target_temp_step\":0.5,\"hvac_modes\":[\"off\",\"heat\",\"auto\"]",
        ["sensor.wohnzimmer_temperatur"] = "\"device_class\":\"temperature\"",
        ["sensor.wohnzimmer_luftfeuchte"] = "\"device_class\":\"humidity\"",
    };

    /// <summary>The rooms (areas) of Home Assistant and their entities.</summary>
    public Dictionary<string, string[]> Areas { get; } = new()
    {
        ["Wohnzimmer"] = ["light.wohnzimmer", "climate.wohnzimmer", "sensor.wohnzimmer_temperatur", "sensor.wohnzimmer_luftfeuchte"],
        ["Küche"] = ["light.kueche"],
    };

    /// <summary>The WAN download / upload of the console (bytes per second) and its status.</summary>
    public (double Down, double Up, string Status) Wan { get; set; } = (15_575_000, 2_975_000, "ok");

    /// <summary>The next answers of the console are 401 (its session expired).</summary>
    public int ExpireSessions { get; set; }

    /// <summary>The REST API's answer at /status.</summary>
    public string RestBody { get; set; } = """{"data":{"items":[{"value":1},{"value":21.5,"name":"Wohnzimmer"}],"state":"ok"},"count":7}""";

    public int SignIns => _signIns;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var authorization = request.Headers.Authorization?.ToString()
                            ?? (request.Headers.TryGetValues("X-API-KEY", out var keys) ? "X-API-KEY " + keys.First()
                                : request.Headers.TryGetValues("X-Api-Key", out var restKeys) ? "X-Api-Key " + restKeys.First() : "");
        Requests.Add((request.Method.Method, uri.PathAndQuery, authorization, body));
        return uri.Host switch
        {
            "ha.test" => HomeAssistant(request, uri),
            "unifi.test" => UniFi(request, uri, body),
            "api.test" => Rest(request, uri),
            _ => Answer(HttpStatusCode.NotFound, "{}"),
        };
    }

    private HttpResponseMessage HomeAssistant(HttpRequestMessage request, Uri uri)
    {
        if (request.Headers.Authorization?.Parameter != HomeAssistantToken)
        {
            return Answer(HttpStatusCode.Unauthorized, "{\"message\":\"Invalid token\"}");
        }

        string State(string entity)
        {
            var (state, unit, name) = States[entity];
            var extra = Attributes.TryGetValue(entity, out var more) ? "," + more : "";
            var attributes = unit.Length > 0 ? $"{{\"unit_of_measurement\":\"{unit}\",\"friendly_name\":\"{name}\"{extra}}}" : $"{{\"friendly_name\":\"{name}\"{extra}}}";
            return $"{{\"entity_id\":\"{entity}\",\"state\":\"{state}\",\"attributes\":{attributes},\"last_changed\":\"2026-11-30T13:30:00+00:00\"}}";
        }

        var path = uri.AbsolutePath;
        if (path == "/api/config")
        {
            return Answer(HttpStatusCode.OK, "{\"version\":\"2026.11.2\",\"location_name\":\"Zuhause\"}");
        }

        if (path == "/api/states")
        {
            return Answer(HttpStatusCode.OK, "[" + string.Join(",", States.Keys.Select(State)) + "]");
        }

        if (path.StartsWith("/api/states/", StringComparison.Ordinal))
        {
            var entity = Uri.UnescapeDataString(path["/api/states/".Length..]);
            return States.ContainsKey(entity) ? Answer(HttpStatusCode.OK, State(entity)) : Answer(HttpStatusCode.NotFound, "{\"message\":\"Entity not found.\"}");
        }

        if (path.StartsWith("/api/services/", StringComparison.Ordinal) && request.Method == HttpMethod.Post)
        {
            return Answer(HttpStatusCode.OK, "[]");
        }

        if (path == "/api/template" && request.Method == HttpMethod.Post)
        {
            // the templates ThixBar asks for: the names of the rooms, the entities of a room
            var template = System.Text.Json.JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("template").GetString() ?? "";
            if (template.Contains("areas()", StringComparison.Ordinal))
            {
                return Answer(HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(Areas.Keys), "text/plain");
            }

            var room = Areas.Keys.FirstOrDefault(name => template.Contains($"area_entities(\"{name}\")", StringComparison.Ordinal));
            return Answer(HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(room is null ? [] : Areas[room]), "text/plain");
        }

        return Answer(HttpStatusCode.NotFound, "{}");
    }

    private HttpResponseMessage UniFi(HttpRequestMessage request, Uri uri, string body)
    {
        if (uri.AbsolutePath == "/api/auth/login")
        {
            if (!body.Contains($"\"password\":\"{UniFiPassword}\"", StringComparison.Ordinal) || !body.Contains($"\"username\":\"{UniFiUser}\"", StringComparison.Ordinal))
            {
                return Answer(HttpStatusCode.Unauthorized, "{}");
            }

            _signIns++;
            var answer = Answer(HttpStatusCode.OK, "{}");
            answer.Headers.Add("Set-Cookie", $"TOKEN=session-{_signIns}; Path=/; Secure; HttpOnly");
            answer.Headers.Add("X-CSRF-Token", $"csrf-{_signIns}");
            return answer;
        }

        if (uri.AbsolutePath != "/proxy/network/api/s/default/stat/health")
        {
            return Answer(HttpStatusCode.NotFound, "{}");
        }

        var cookie = request.Headers.TryGetValues("Cookie", out var cookies) ? string.Join(";", cookies) : "";
        var apiKey = request.Headers.TryGetValues("X-API-KEY", out var keys) ? keys.First() : "";
        var signedIn = apiKey == UniFiApiKey || cookie.Contains($"TOKEN=session-{_signIns}", StringComparison.Ordinal) && _signIns > 0;
        if (ExpireSessions > 0 && apiKey.Length == 0)
        {
            ExpireSessions--;
            return Answer(HttpStatusCode.Unauthorized, "{}");
        }

        if (!signedIn)
        {
            return Answer(HttpStatusCode.Unauthorized, "{}");
        }

        return Answer(HttpStatusCode.OK, $$"""
            {"meta":{"rc":"ok"},"data":[
              {"subsystem":"wan","status":"{{Wan.Status}}","rx_bytes-r":{{Wan.Down}},"tx_bytes-r":{{Wan.Up}},"wan_ip":"203.0.113.42","gw_system-stats":{"uptime":"1051020"} },
              {"subsystem":"www","status":"ok","latency":8,"uptime":1051020},
              {"subsystem":"wlan","num_user":17,"num_guest":2},
              {"subsystem":"lan","num_user":9,"num_guest":0}]}
            """);
    }

    private HttpResponseMessage Rest(HttpRequestMessage request, Uri uri) => uri.AbsolutePath switch
    {
        "/status" => Answer(HttpStatusCode.OK, RestBody),
        "/secret" => request.Headers.TryGetValues("X-Api-Key", out var keys) && keys.First() == ApiKey
            ? Answer(HttpStatusCode.OK, "{\"value\":99}")
            : Answer(HttpStatusCode.Forbidden, "{}"),
        "/text" => Answer(HttpStatusCode.OK, "  \n42 Besucher heute\nzweite Zeile", "text/plain"),
        _ => Answer(HttpStatusCode.NotFound, "{\"error\":\"not here\"}"),
    };

    private static HttpResponseMessage Answer(HttpStatusCode status, string body, string mediaType = "application/json") =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
}
