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
        UiTestApp.BeginTest();
        Folder = Path.Combine(Path.GetTempPath(), "thixbar-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        WidgetEngine.ResetForTests();
        BarStore.Close();
        AppPaths.UseDirectoryForTests(Folder);
        SettingsStore.Reset();
        TokenStore.UseMemoryForTests(true);
        CloudHandoff.Folder = Path.Combine(Folder, "handoff"); // never the sign-in a real MatLauncher left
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
        WidgetSources.ResetForTests();
        FritzBoxSession.ResetForTests();
        HomeAssistantSocket.ForTests = Server.Command;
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
        try
        {
            UiTestApp.CloseWindows();
        }
        finally
        {
            Restore();
        }
    }

    private void Restore()
    {
        WidgetEngine.ResetForTests();
        SyncService.Stop();
        ProcessRunner.ForTests = null;
        SystemStats.ForTests = null;
        HttpClients.HandlerForTests = null;
        WidgetSources.PingForTests = null;
        HomeAssistantSocket.ForTests = null;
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

    /// <summary>A FRITZ!Box with its user (or without: only the UPnP status).</summary>
    public Connection AddFritzBox(string name = "FRITZ!Box", bool withUser = true, string password = FakeServer.FritzBoxPassword, string url = "http://fritz.test") =>
        ConnectionService.Create(new ConnectionInput
        {
            Name = name, Kind = ConnectionKind.FritzBox, Url = url, UserName = withUser ? FakeServer.FritzBoxUser : "", Secret = withUser ? password : "",
        });
}

/// <summary>The inputs of widgets the tests make: a name and its values (this computer, Home Assistant, UniFi, FRITZ!Box, web, script, ping, clock).</summary>
internal static class Inputs
{
    public static WidgetValue FritzBox(Guid connection, FritzBoxMetric metric, ValueLook? look = null, string label = "") =>
        new() { Label = label, Source = WidgetSource.FritzBox, FritzBox = new() { ConnectionId = connection, Metric = metric }, Look = look ?? new() };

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
/// Home Assistant (http://ha.test:8123), a UniFi OS console (https://unifi.test: sign-in with cookie and CSRF token, or the API key), a FRITZ!Box
/// (http://fritz.test:49000: UPnP IGD, tr64desc.xml, TR-064 behind digest authentication with a nonce, the online monitor, the host list, the
/// Wi-Fi with a guest network that SetEnable switches), a box that is not reachable (offline.test) and a REST API (https://api.test) in memory –
/// the answers the tests read, and every request they got.
/// </summary>
internal sealed class FakeServer : HttpMessageHandler
{
    public const string HomeAssistantToken = "ha-token-123";
    public const string UniFiUser = "thixbar";
    public const string UniFiPassword = "unifi-geheim";
    public const string UniFiApiKey = "unifi-key-9";
    public const string ApiKey = "rest-key-7";
    public const string FritzBoxUser = "thixbar";
    public const string FritzBoxPassword = "fritz-geheim";
    public const string FritzBoxRealm = "F!Box SOAP-Auth";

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

    /// <summary>The sensors of the energy dashboard (the template of the energy widget reads them).</summary>
    public Dictionary<string, (string State, string Unit, string Name)> EnergyStates { get; } = new()
    {
        ["sensor.netz_leistung"] = ("-1800", "W", "Netz Leistung"),
        ["sensor.solar_leistung"] = ("3.4", "kW", "PV Leistung"),
        ["sensor.akku_leistung"] = ("-400", "W", "Akku Leistung"),
        ["sensor.akku_ladung"] = ("76", "%", "Akku Ladung"),
        ["sensor.waschmaschine_leistung"] = ("310", "W", "Waschmaschine Leistung"),
        ["sensor.waschmaschine_energie"] = ("12.4", "kWh", "Waschmaschine Energie"),
        ["sensor.gas_zaehler"] = ("1234.5", "m³", "Gaszähler"),
    };

    /// <summary>What the energy dashboard of Home Assistant is set up with (energy/get_prefs) – today's format, one grid per connection.</summary>
    public string EnergyPrefs { get; set; } = """
        {"energy_sources":[
          {"type":"grid","stat_energy_from":"sensor.netz_bezug","stat_energy_to":"sensor.netz_einspeisung","stat_rate":"sensor.netz_leistung","name":"Netz"},
          {"type":"solar","stat_energy_from":"sensor.solar_energie","stat_rate":"sensor.solar_leistung","config_entry_solar_forecast":null},
          {"type":"battery","stat_energy_from":"sensor.akku_entladen","stat_energy_to":"sensor.akku_geladen","stat_rate":"sensor.akku_leistung","stat_soc":"sensor.akku_ladung"},
          {"type":"gas","stat_energy_from":"sensor.gas_zaehler","stat_cost":null}],
         "device_consumption":[{"stat_consumption":"sensor.waschmaschine_energie","stat_rate":"sensor.waschmaschine_leistung","name":"Waschmaschine"}],
         "device_consumption_water":[]}
        """;

    /// <summary>
    /// The statistics of today, two hours from 9 and 10 o'clock (recorder/statistics_during_period, period "hour", kWh and m³); "@n" is the start of
    /// the asked day + n hours in milliseconds.
    /// </summary>
    public string EnergyStatistics { get; set; } = """
        {"sensor.solar_energie":[{"start":@9,"end":@10,"change":1.0},{"start":@10,"end":@11,"change":2.0}],
         "sensor.netz_bezug":[{"start":@9,"end":@10,"change":0.5},{"start":@10,"end":@11,"change":0}],
         "sensor.netz_einspeisung":[{"start":@9,"end":@10,"change":0.2},{"start":@10,"end":@11,"change":1.5}],
         "sensor.akku_entladen":[{"start":@9,"end":@10,"change":0},{"start":@10,"end":@11,"change":0.2}],
         "sensor.akku_geladen":[{"start":@9,"end":@10,"change":0.3},{"start":@10,"end":@11,"change":0}],
         "sensor.waschmaschine_energie":[{"start":@9,"end":@10,"change":0.4},{"start":@10,"end":@11,"change":0.5}],
         "sensor.gas_zaehler":[{"start":@9,"end":@10,"change":0.8}]}
        """;

    /// <summary>
    /// The power curve of today (period "5minute", the means in kW and %): six points from 10 o'clock – the sun 3,0 … 3,5 kW, the grid taking
    /// 1,5 … 1,9 kW, the battery charging with 0,4 kW from 70 to 75 %.
    /// </summary>
    public string PowerStatistics { get; set; } = """
        {"sensor.solar_leistung":[{"start":@10:00,"mean":3.0},{"start":@10:05,"mean":3.2},{"start":@10:10,"mean":3.4},{"start":@10:15,"mean":3.5},{"start":@10:20,"mean":3.4},{"start":@10:25,"mean":3.3}],
         "sensor.netz_leistung":[{"start":@10:00,"mean":-1.5},{"start":@10:05,"mean":-1.6},{"start":@10:10,"mean":-1.8},{"start":@10:15,"mean":-1.9},{"start":@10:20,"mean":-1.8},{"start":@10:25,"mean":-1.7}],
         "sensor.akku_leistung":[{"start":@10:00,"mean":-0.4},{"start":@10:05,"mean":-0.4},{"start":@10:10,"mean":-0.4},{"start":@10:15,"mean":-0.4},{"start":@10:20,"mean":-0.4},{"start":@10:25,"mean":-0.4}],
         "sensor.akku_ladung":[{"start":@10:00,"mean":70},{"start":@10:05,"mean":71},{"start":@10:10,"mean":72},{"start":@10:15,"mean":73},{"start":@10:20,"mean":74},{"start":@10:25,"mean":75}]}
        """;

    /// <summary>The energy dashboard is not set up: get_prefs answers "not_found".</summary>
    public bool EnergyMissing { get; set; }

    /// <summary>The statistics cannot be read (the recorder is busy).</summary>
    public bool StatisticsFail { get; set; }

    /// <summary>The power curve is refused (an older Home Assistant), the energy of the hours is not.</summary>
    public bool CurveFail { get; set; }

    /// <summary>The token is not an administrator's: /api/template answers 401.</summary>
    public bool TemplatesForbidden { get; set; }

    /// <summary>The commands that came over the WebSocket API.</summary>
    public List<System.Text.Json.Nodes.JsonObject> Commands { get; } = [];

    /// <summary>Answers a command of the WebSocket API of Home Assistant.</summary>
    public (System.Text.Json.Nodes.JsonNode? Result, string? ErrorCode, string? ErrorMessage) Command(string url, System.Text.Json.Nodes.JsonObject command)
    {
        Commands.Add(command);
        if (url != "http://ha.test:8123")
        {
            return (null, "unknown", "Unbekannter Home Assistant");
        }

        return command["type"]?.GetValue<string>() switch
        {
            "energy/get_prefs" when EnergyMissing => (null, "not_found", "No prefs"),
            "energy/get_prefs" => (System.Text.Json.Nodes.JsonNode.Parse(EnergyPrefs), null, null),
            "recorder/statistics_during_period" when StatisticsFail => (null, "home_assistant_error", "Recorder is busy"),
            "recorder/statistics_during_period" when command["period"]?.GetValue<string>() == "5minute" && CurveFail => (null, "invalid_format", "Unknown period"),
            "recorder/statistics_during_period" => (System.Text.Json.Nodes.JsonNode.Parse(AtDay(command["period"]?.GetValue<string>() == "5minute" ? PowerStatistics : EnergyStatistics, command)), null, null),
            _ => (null, "unknown_command", "Unknown command."),
        };
    }

    /// <summary>The times of an answer of statistics: "@9" (9 hours) or "@10:05" after the asked start, in milliseconds.</summary>
    private static string AtDay(string statistics, System.Text.Json.Nodes.JsonObject command)
    {
        var start = DateTimeOffset.Parse(command["start_time"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);
        return System.Text.RegularExpressions.Regex.Replace(statistics, @"@(\d+)(?::(\d+))?", match =>
            start.AddHours(int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
                .AddMinutes(match.Groups[2].Success ? int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 0)
                .ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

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

    // ---- The FRITZ!Box -------------------------------------------------------------------------------------------------

    /// <summary>"Zugriff für Anwendungen zulassen" is on: tr64desc.xml and TR-064 answer.</summary>
    public bool FritzTr64 { get; set; } = true;

    /// <summary>"Statusinformationen über UPnP übertragen" is on: the IGD control URLs answer.</summary>
    public bool FritzUpnp { get; set; } = true;

    /// <summary>The bytes per second now (UPnP) and the line (bits per second).</summary>
    public (double Down, double Up) FritzRate { get; set; } = (12_500_000, 2_500_000);

    public (double Down, double Up) FritzLine { get; set; } = (250_000_000, 40_000_000);

    /// <summary>The number of WLANConfiguration services (3: dual-band and the guest network; 4: tri-band).</summary>
    public int FritzWlans { get; set; } = 3;

    /// <summary>X_AVM-DE_GetWLANExtInfo is known and names the guest network ("guest" on the last one); false: an older FRITZ!OS.</summary>
    public bool FritzExtInfo { get; set; } = true;

    public bool FritzGuestOn { get; set; } = true;

    /// <summary>The user has the right "FRITZ!Box Einstellungen" (BoxAdmin readwrite).</summary>
    public bool FritzMaySwitch { get; set; } = true;

    /// <summary>The internet connection (WANIPConnection, also on TR-064 as WANPPPConnection).</summary>
    public string FritzConnection { get; set; } = "Connected";

    /// <summary>The SOAP actions the box was asked ("WANCommonIFC1#GetAddonInfos", "wlanconfiguration3#SetEnable" …).</summary>
    public List<string> FritzActions { get; } = [];

    /// <summary>How many 401 with a challenge the box answered.</summary>
    public int FritzChallenges { get; private set; }

    private string _nonce = "nonce-1";
    private int _lastCount;

    /// <summary>The box takes a new nonce: the next request with the old one gets a 401 with stale=true.</summary>
    public void RotateFritzNonce()
    {
        _nonce = $"nonce-{int.Parse(_nonce[6..], System.Globalization.CultureInfo.InvariantCulture) + 1}";
        _lastCount = 0;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var authorization = request.Headers.Authorization?.ToString()
                            ?? (request.Headers.TryGetValues("X-API-KEY", out var keys) ? "X-API-KEY " + keys.First()
                                : request.Headers.TryGetValues("X-Api-Key", out var restKeys) ? "X-Api-Key " + restKeys.First() : "");
        Requests.Add((request.Method.Method, uri.PathAndQuery, authorization, body));
        if (uri.Host == "offline.test")
        {
            throw new HttpRequestException(HttpRequestError.ConnectionError, "No connection could be made.");
        }

        return uri.Host switch
        {
            "fritz.test" when uri.Port == 49000 => FritzBox(request, uri),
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
            var (state, unit, name) = States.TryGetValue(entity, out var known) ? known : EnergyStates[entity];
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
            return States.ContainsKey(entity) || EnergyStates.ContainsKey(entity) ? Answer(HttpStatusCode.OK, State(entity)) : Answer(HttpStatusCode.NotFound, "{\"message\":\"Entity not found.\"}");
        }

        if (path.StartsWith("/api/services/", StringComparison.Ordinal) && request.Method == HttpMethod.Post)
        {
            return Answer(HttpStatusCode.OK, "[]");
        }

        if (path == "/api/template" && request.Method == HttpMethod.Post && TemplatesForbidden)
        {
            // the template API is for administrators only
            return Answer(HttpStatusCode.Unauthorized, "{\"message\":\"Unauthorized\"}");
        }

        if (path == "/api/template" && request.Method == HttpMethod.Post)
        {
            // the templates ThixBar asks for: the names of the rooms, the entities of a room
            var template = System.Text.Json.JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.GetProperty("template").GetString() ?? "";
            if (template.StartsWith("{% set ids = ", StringComparison.Ordinal))
            {
                // the sensors of the energy widget: [[id, state, unit, name], …]
                var list = template["{% set ids = ".Length..template.IndexOf(" %}", StringComparison.Ordinal)];
                var rows = System.Text.Json.JsonSerializer.Deserialize<string[]>(list)!.Select(id =>
                    EnergyStates.TryGetValue(id, out var sensor) || States.TryGetValue(id, out sensor) ? new[] { id, sensor.State, sensor.Unit, sensor.Name } : [id, "unknown", "", ""]);
                return Answer(HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(rows), "text/plain");
            }

            if (template.Contains("ns.rooms", StringComparison.Ordinal))
            {
                // every room with its id, name and entities (those of its devices included)
                var rooms = Areas.Select(area => new Dictionary<string, object>
                {
                    ["id"] = area.Key.ToLowerInvariant().Replace("ü", "ue", StringComparison.Ordinal).Replace("ä", "ae", StringComparison.Ordinal),
                    ["name"] = area.Key,
                    ["entities"] = area.Value,
                });
                return Answer(HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(rooms), "text/plain");
            }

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

    private HttpResponseMessage FritzBox(HttpRequestMessage request, Uri uri)
    {
        var path = uri.AbsolutePath;
        var soapAction = request.Headers.TryGetValues("SOAPACTION", out var actions) ? actions.First().Trim('"') : "";
        var action = soapAction.Split('#').Last();
        if (soapAction.Length > 0)
        {
            FritzActions.Add($"{path.Split('/').Last()}#{action}");
        }

        if (!FritzTr64 && (path == "/tr64desc.xml" || path.StartsWith("/upnp/", StringComparison.Ordinal)))
        {
            return Answer(HttpStatusCode.NotFound, "");
        }

        if (path == "/tr64desc.xml")
        {
            var services = new List<string> { "DeviceInfo:1", "WANCommonInterfaceConfig:1", "WANPPPConnection:1", "WANIPConnection:1", "Hosts:1", "LANConfigSecurity:1" };
            services.AddRange(Enumerable.Range(1, FritzWlans).Select(index => $"WLANConfiguration:{index}"));
            var list = string.Concat(services.Select(service =>
                $"<service><serviceType>urn:dslforum-org:service:{service}</serviceType><serviceId>urn:x</serviceId><controlURL>/upnp/control/{Control(service)}</controlURL><SCPDURL>/x.xml</SCPDURL></service>"));
            return Answer(HttpStatusCode.OK, $"""
                <?xml version="1.0"?>
                <root xmlns="urn:dslforum-org:device-1-0"><specVersion><major>1</major><minor>0</minor></specVersion>
                <device><deviceType>urn:dslforum-org:device:InternetGatewayDevice:1</deviceType><friendlyName>FRITZ!Box 7590 AX</friendlyName><manufacturer>AVM</manufacturer>
                <modelName>FRITZ!Box 7590 AX</modelName><serviceList>{list}</serviceList>
                <deviceList><device><deviceType>urn:dslforum-org:device:LANDevice:1</deviceType><friendlyName>LAN</friendlyName></device></deviceList></device></root>
                """, "text/xml");
        }

        if (path.StartsWith("/igdupnp/control/", StringComparison.Ordinal))
        {
            if (!FritzUpnp)
            {
                return Fault(401, "Invalid Action");
            }

            return action switch
            {
                "GetAddonInfos" => Soap(action, $"<NewByteSendRate>{FritzRate.Up}</NewByteSendRate><NewByteReceiveRate>{FritzRate.Down}</NewByteReceiveRate><NewX_AVM_DE_TotalBytesSent64>123</NewX_AVM_DE_TotalBytesSent64><NewX_AVM_DE_TotalBytesReceived64>456</NewX_AVM_DE_TotalBytesReceived64>"),
                "GetCommonLinkProperties" => Soap(action, LinkProperties()),
                "GetStatusInfo" => Soap(action, StatusInfo()),
                "GetExternalIPAddress" => Soap(action, "<NewExternalIPAddress>203.0.113.7</NewExternalIPAddress>"),
                _ => Fault(401, "Invalid Action"),
            };
        }

        if (path == "/devicehostlist.lua")
        {
            return uri.Query == "?sid=7a1b2c"
                ? Answer(HttpStatusCode.OK, """
                    <?xml version="1.0" encoding="utf-8"?>
                    <List>
                    <Item><Index>1</Index><IPAddress>192.168.178.20</IPAddress><MACAddress>AA:BB:CC:00:00:01</MACAddress><Active>1</Active><HostName>anna-pc</HostName><InterfaceType>Ethernet</InterfaceType></Item>
                    <Item><Index>2</Index><IPAddress>192.168.178.21</IPAddress><MACAddress>AA:BB:CC:00:00:02</MACAddress><Active>1</Active><HostName>pixel</HostName><InterfaceType>802.11</InterfaceType></Item>
                    <Item><Index>3</Index><IPAddress>192.168.178.22</IPAddress><MACAddress>AA:BB:CC:00:00:03</MACAddress><Active>1</Active><HostName>ipad</HostName><InterfaceType>802.11</InterfaceType></Item>
                    <Item><Index>4</Index><IPAddress>192.168.178.23</IPAddress><MACAddress>AA:BB:CC:00:00:04</MACAddress><Active>0</Active><HostName>drucker</HostName><InterfaceType>Ethernet</InterfaceType></Item>
                    </List>
                    """, "text/xml")
                : Answer(HttpStatusCode.Forbidden, "");
        }

        if (!path.StartsWith("/upnp/control/", StringComparison.Ordinal))
        {
            return Answer(HttpStatusCode.NotFound, "");
        }

        // TR-064: HTTP digest (MD5, qop=auth) with the nonce of now and a count that grows
        var digest = request.Headers.TryGetValues("Authorization", out var values) ? values.First() : "";
        var pairs = Digest.Pairs(digest.StartsWith("Digest ", StringComparison.Ordinal) ? digest["Digest ".Length..] : "");
        var stale = pairs.GetValueOrDefault("nonce") is { Length: > 0 } nonce && nonce != _nonce;
        var count = int.TryParse(pairs.GetValueOrDefault("nc"), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var nc) ? nc : 0;
        var ha1 = Digest.Md5($"{pairs.GetValueOrDefault("username")}:{FritzBoxRealm}:{FritzBoxPassword}");
        var expected = Digest.Md5($"{ha1}:{_nonce}:{pairs.GetValueOrDefault("nc")}:{pairs.GetValueOrDefault("cnonce")}:auth:{Digest.Md5($"POST:{uri.PathAndQuery}")}");
        var replayed = !stale && count <= _lastCount;
        if (stale || replayed || pairs.GetValueOrDefault("username") != FritzBoxUser || pairs.GetValueOrDefault("qop") != "auth" || pairs.GetValueOrDefault("uri") != uri.PathAndQuery
            || pairs.GetValueOrDefault("realm") != FritzBoxRealm || pairs.GetValueOrDefault("response") != expected)
        {
            // every challenge brings a new nonce; an old one (or a count used before) is "stale": sign the same request again
            FritzChallenges++;
            RotateFritzNonce();
            var challenge = Answer(HttpStatusCode.Unauthorized, "<html>401 Unauthorized</html>", "text/html");
            challenge.Headers.TryAddWithoutValidation("WWW-Authenticate", $"Digest realm=\"{FritzBoxRealm}\", nonce=\"{_nonce}\", algorithm=MD5, qop=\"auth\"{(stale || replayed ? ", stale=true" : "")}");
            return challenge;
        }

        _lastCount = count;
        var service = path["/upnp/control/".Length..];
        var arguments = System.Xml.Linq.XDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).Descendants()
            .Where(element => element.Parent?.Name.LocalName == action).ToDictionary(element => element.Name.LocalName, element => element.Value);
        var wlan = service.StartsWith("wlanconfiguration", StringComparison.Ordinal) ? int.Parse(service["wlanconfiguration".Length..], System.Globalization.CultureInfo.InvariantCulture) : 0;
        var isGuest = wlan == FritzWlans && FritzWlans >= 3;
        return (service, action) switch
        {
            ("deviceinfo1", "GetInfo") => Soap(action, "<NewManufacturerName>AVM</NewManufacturerName><NewModelName>FRITZ!Box 7590 AX</NewModelName><NewSoftwareVersion>154.08.02</NewSoftwareVersion>"),
            ("wancommoninterfaceconfig1", "X_AVM-DE_GetOnlineMonitor") when arguments.GetValueOrDefault("NewSyncGroupIndex") == "0" => Soap(action,
                "<NewTotalNumberSyncGroups>1</NewTotalNumberSyncGroups><NewSyncgroupName>sync_dsl</NewSyncgroupName><NewSyncgroupMode>VDSL</NewSyncgroupMode>"
                + "<Newmax_ds>31250000</Newmax_ds><Newmax_us>5000000</Newmax_us><Newds_current_bps>3125000,1000,2000</Newds_current_bps><Newmc_current_bps>0,0,0</Newmc_current_bps>"
                + "<Newus_current_bps>625000,10,20</Newus_current_bps><Newprio_realtime_bps>0</Newprio_realtime_bps>"),
            ("wancommoninterfaceconfig1", "GetCommonLinkProperties") => Soap(action, LinkProperties()),
            ("wanpppconnection1" or "wanipconnection1", "GetStatusInfo") => Soap(action, StatusInfo()),
            ("wanpppconnection1" or "wanipconnection1", "GetExternalIPAddress") => Soap(action, "<NewExternalIPAddress>203.0.113.7</NewExternalIPAddress>"),
            ("hosts1", "X_AVM-DE_GetHostListPath") => Soap(action, "<NewX_AVM-DE_HostListPath>/devicehostlist.lua?sid=7a1b2c</NewX_AVM-DE_HostListPath>"),
            ("lanconfigsecurity1", "X_AVM-DE_GetCurrentUser") => Soap(action, $"<NewX_AVM-DE_CurrentUsername>{FritzBoxUser}</NewX_AVM-DE_CurrentUsername><NewX_AVM-DE_CurrentUserRights>"
                + System.Security.SecurityElement.Escape($"<rights><path>BoxAdmin</path><access>{(FritzMaySwitch ? "readwrite" : "readonly")}</access><path>Phone</path><access>readwrite</access></rights>")
                + "</NewX_AVM-DE_CurrentUserRights>"),
            (_, "X_AVM-DE_GetWLANExtInfo") when wlan > 0 && FritzExtInfo && wlan == 1 => Fault(820, "Internal Error"),
            (_, "X_AVM-DE_GetWLANExtInfo") when wlan > 0 && FritzExtInfo => Soap(action, $"<NewX_AVM-DE_APEnabled>{(isGuest && FritzGuestOn ? 1 : 1)}</NewX_AVM-DE_APEnabled><NewX_AVM-DE_APType>{(isGuest ? "guest" : "normal")}</NewX_AVM-DE_APType>"),
            (_, "GetInfo") when wlan > 0 => Soap(action,
                $"<NewEnable>{(isGuest ? FritzGuestOn ? 1 : 0 : 1)}</NewEnable><NewStatus>{(isGuest && !FritzGuestOn ? "Disabled" : "Up")}</NewStatus><NewSSID>{(isGuest ? "FRITZ!Box Gastzugang" : $"FRITZ!Box 7590 AX {wlan}")}</NewSSID>"),
            (_, "SetEnable") when wlan > 0 && !FritzMaySwitch => Fault(606, "Action Not Authorized"),
            (_, "SetEnable") when wlan > 0 => SetEnable(isGuest, arguments.GetValueOrDefault("NewEnable") == "1"),
            _ => Fault(401, "Invalid Action"),
        };
    }

    private HttpResponseMessage SetEnable(bool isGuest, bool on)
    {
        if (isGuest)
        {
            FritzGuestOn = on;
        }

        return Soap("SetEnable", "");
    }

    private string LinkProperties() =>
        $"<NewWANAccessType>DSL</NewWANAccessType><NewLayer1UpstreamMaxBitRate>{FritzLine.Up}</NewLayer1UpstreamMaxBitRate><NewLayer1DownstreamMaxBitRate>{FritzLine.Down}</NewLayer1DownstreamMaxBitRate><NewPhysicalLinkStatus>Up</NewPhysicalLinkStatus>";

    private string StatusInfo() => $"<NewConnectionStatus>{FritzConnection}</NewConnectionStatus><NewLastConnectionError>ERROR_NONE</NewLastConnectionError><NewUptime>273600</NewUptime>";

    private static string Control(string service) => service.Replace(":", "", StringComparison.Ordinal).ToLowerInvariant();

    private static HttpResponseMessage Soap(string action, string arguments) => Answer(HttpStatusCode.OK, $"""
        <?xml version="1.0"?>
        <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/">
        <s:Body><u:{action}Response xmlns:u="urn:dslforum-org:service:x">{arguments}</u:{action}Response></s:Body></s:Envelope>
        """, "text/xml");

    private static HttpResponseMessage Fault(int code, string description) => Answer(HttpStatusCode.InternalServerError, $"""
        <?xml version="1.0"?>
        <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/">
        <s:Body><s:Fault><faultcode>s:Client</faultcode><faultstring>UPnPError</faultstring><detail><UPnPError xmlns="urn:schemas-upnp-org:control-1-0">
        <errorCode>{code}</errorCode><errorDescription>{description}</errorDescription></UPnPError></detail></s:Fault></s:Body></s:Envelope>
        """, "text/xml");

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
