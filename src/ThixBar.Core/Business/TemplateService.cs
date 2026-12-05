using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// The templates ("Vorlagen") a new widget starts from: this computer, Home Assistant, UniFi, FRITZ!Box, web services and scripts – each a ready widget
/// with its values, look, thresholds and actions. A template that reads from a data source takes the first one of its kind (the form lets the person
/// choose another, or asks for one when there is none).
/// </summary>
public static class TemplateService
{
    public const string Computer = "Dieser Computer";
    public const string HomeAssistantCategory = "Home Assistant";
    public const string UniFiCategory = "UniFi";
    public const string FritzBoxCategory = "FRITZ!Box";
    public const string WebCategory = "Web & APIs";
    public const string ScriptCategory = "Skripte";

    public static readonly IReadOnlyList<string> Categories = [Computer, HomeAssistantCategory, UniFiCategory, FritzBoxCategory, WebCategory, ScriptCategory];

    public static IReadOnlyList<WidgetTemplate> All { get; } = Build();

    public static WidgetTemplate? Find(string id) => All.FirstOrDefault(template => template.Id == id);

    /// <summary>The templates that make sense on this system (a PowerShell script of Windows is not offered on a Mac).</summary>
    public static IReadOnlyList<WidgetTemplate> ForThisSystem() => All.Where(template => template.Widget.Platforms switch
    {
        WidgetPlatforms.Windows => OperatingSystem.IsWindows(),
        WidgetPlatforms.MacOS => OperatingSystem.IsMacOS(),
        _ => true,
    }).ToList();

    /// <summary>The form's input for a new widget from a template: a free name, the first data source of the kind it needs for every value.</summary>
    public static WidgetInput InputFor(WidgetTemplate template)
    {
        var input = template.Widget with { TemplateId = template.Id };
        var names = WidgetService.List().Select(widget => widget.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var name = input.Name;
        for (var number = 2; names.Contains(name); number++)
        {
            name = $"{input.Name} {number}";
        }

        input = input with { Name = name };
        if (template.NeedsConnection is not { } kind || ConnectionService.OfKind(kind).FirstOrDefault() is not { } connection)
        {
            return input;
        }

        var values = input.Values.Select(value => kind switch
        {
            ConnectionKind.HomeAssistant when value.Source == WidgetSource.HomeAssistant && value.HomeAssistant.ConnectionId == Guid.Empty =>
                value with { HomeAssistant = value.HomeAssistant with { ConnectionId = connection.Id } },
            ConnectionKind.UniFi when value.Source == WidgetSource.UniFi && value.UniFi.ConnectionId == Guid.Empty =>
                value with { UniFi = value.UniFi with { ConnectionId = connection.Id } },
            ConnectionKind.FritzBox when value.Source == WidgetSource.FritzBox && value.FritzBox.ConnectionId == Guid.Empty =>
                value with { FritzBox = value.FritzBox with { ConnectionId = connection.Id } },
            ConnectionKind.Web when value.Source == WidgetSource.Web && value.Web.ConnectionId == Guid.Empty =>
                value with { Web = value.Web with { ConnectionId = connection.Id } },
            _ => value,
        }).ToList();
        WidgetAction WithAddress(WidgetAction action) =>
            kind is ConnectionKind.UniFi or ConnectionKind.FritzBox && action.Kind == ActionKind.OpenUrl && action.Target.Length == 0 ? action with { Target = connection.Url } : action;
        return input with { Values = values, Click = WithAddress(input.Click), QuickActions = input.QuickActions.Select(WithAddress).ToList() };
    }

    /// <summary>How many widgets were made from a template.</summary>
    public static int UsedBy(string templateId) => WidgetService.List().Count(widget => widget.TemplateId == templateId);

    private static WidgetAction Details() => new() { Kind = ActionKind.ShowDetails };

    private static WidgetAction Refresh() => new() { Kind = ActionKind.Refresh, Label = "Aktualisieren", Icon = "refresh" };

    private static WidgetValue System(SystemMetric metric, string label = "", ValueLook? look = null, string target = "") =>
        new() { Label = label, Source = WidgetSource.System, System = new() { Metric = metric, Target = target }, Look = look ?? new() };

    private static WidgetValue Entity(string entity, string label = "", ValueLook? look = null, string attribute = "") =>
        new() { Label = label, Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Mode = HomeAssistantMode.State, Entities = [entity], Attribute = attribute }, Look = look ?? new() };

    private static WidgetValue UniFi(UniFiMetric metric, string label = "", ValueLook? look = null) =>
        new() { Label = label, Source = WidgetSource.UniFi, UniFi = new() { Metric = metric }, Look = look ?? new() };

    private static WidgetValue FritzBox(FritzBoxMetric metric, string label = "", ValueLook? look = null) =>
        new() { Label = label, Source = WidgetSource.FritzBox, FritzBox = new() { Metric = metric }, Look = look ?? new() };

    private static WidgetValue Web(string url, string path, string label = "", ValueLook? look = null) =>
        new() { Label = label, Source = WidgetSource.Web, Web = new() { Url = url, JsonPath = path }, Look = look ?? new() };

    private static WidgetValue Script(ScriptShell shell, string code, string label = "", ValueLook? look = null) =>
        new() { Label = label, Source = WidgetSource.Script, Script = new() { Shell = shell, Code = code }, Look = look ?? new() };

    private static List<WidgetTemplate> Build()
    {
        var openUniFi = new WidgetAction { Kind = ActionKind.OpenUrl, Label = "Konsole öffnen", Icon = "external" };
        var openFritzBox = new WidgetAction { Kind = ActionKind.OpenUrl, Label = "FRITZ!Box öffnen", Icon = "external" };
        var download = new ValueLook { Icon = "arrow-down", Color = WidgetColor.Green };
        var upload = new ValueLook { Icon = "arrow-up", Color = WidgetColor.Blue };
        return
        [
            // ---- This computer ----------------------------------------------------------------------------------------
            new("cpu-load", "CPU-Last", "Wie stark der Prozessor arbeitet – als Kurve mit dem Wert daneben, gelb ab 80 %, rot ab 95 %.", Computer, "cpu", new WidgetInput
            {
                Name = "CPU", IntervalSeconds = 2,
                Values = [System(SystemMetric.CpuLoad, "CPU", new() { WarningAbove = 80, CriticalAbove = 95, Decimals = 0 })],
                Look = new() { Visual = WidgetVisual.Graph, GraphStyle = GraphStyle.Area, Icon = "cpu", ChartWidth = 44, GraphPoints = 30 },
                Click = Details(),
            }),
            new("system-overview", "System auf einen Blick", "CPU und Arbeitsspeicher als zwei Balken übereinander – mit Namen und Werten daneben.", Computer, "activity", new WidgetInput
            {
                Name = "System", IntervalSeconds = 3,
                Values =
                [
                    System(SystemMetric.CpuLoad, "CPU", new() { ShowLabel = true, Decimals = 0, WarningAbove = 80, CriticalAbove = 95 }),
                    System(SystemMetric.Memory, "RAM", new() { ShowLabel = true, Decimals = 0, WarningAbove = 85, CriticalAbove = 95 }),
                ],
                Look = new() { Visual = WidgetVisual.Bars, Icon = "activity", ChartWidth = 44, Thickness = 4 },
                Click = Details(),
            }),
            new("cpu-temperature", "CPU-Temperatur", "Die Temperatur, die die Firmware meldet (Windows, ohne Treiber). Gelb ab 75 °C, rot ab 90 °C.", Computer, "thermometer", new WidgetInput
            {
                Name = "CPU-Temperatur", IntervalSeconds = 5,
                Values = [System(SystemMetric.CpuTemperature, "Temperatur", new() { WarningAbove = 75, CriticalAbove = 90, Decimals = 0 })],
                Look = new() { Icon = "thermometer", IconColor = WidgetColor.Amber },
                Click = Details(),
            }),
            new("memory", "Arbeitsspeicher", "Wie viel vom Arbeitsspeicher belegt ist – als Balken, belegt, frei und gesamt im Fenster.", Computer, "memory", new WidgetInput
            {
                Name = "Arbeitsspeicher", IntervalSeconds = 5,
                Values = [System(SystemMetric.Memory, "Belegt", new() { WarningAbove = 85, CriticalAbove = 95, Decimals = 0 })],
                Look = new() { Visual = WidgetVisual.Bars, Icon = "memory", IconColor = WidgetColor.Violet, Thickness = 6, ChartWidth = 40 },
                Click = Details(),
            }),
            new("network", "Netzwerk", "Download und Upload aller Adapter in Mbit/s – übereinander mit Pfeilen, so springt nichts daneben.", Computer, "arrow-up-down", new WidgetInput
            {
                Name = "Netzwerk", IntervalSeconds = 2,
                Values = [System(SystemMetric.NetworkUp, "Upload", upload), System(SystemMetric.Network, "Download", download)],
                Look = new() { Visual = WidgetVisual.Stacked, Icon = "arrow-up-down", ShowIcon = false, Compact = true },
                Click = Details(),
            }),
            new("network-graph", "Netzwerk-Kurve", "Download und Upload als zwei Kurven – die Werte daneben.", Computer, "activity", new WidgetInput
            {
                Name = "Netzwerk-Kurve", IntervalSeconds = 2,
                Values = [System(SystemMetric.Network, "Download", download), System(SystemMetric.NetworkUp, "Upload", upload)],
                Look = new() { Visual = WidgetVisual.Graph, GraphStyle = GraphStyle.Line, Icon = "arrow-up-down", ShowIcon = false, ChartWidth = 56, GraphPoints = 40, SharedScale = true },
                Click = Details(),
            }),
            new("disk", "Systemlaufwerk", "Wie voll die Systemfestplatte ist – als Ring. Gelb ab 85 %, rot ab 95 %.", Computer, "hard-drive", new WidgetInput
            {
                Name = "Systemlaufwerk", IntervalSeconds = 300,
                Values = [System(SystemMetric.Disk, "Belegt", new() { WarningAbove = 85, CriticalAbove = 95 })],
                Look = new() { Visual = WidgetVisual.Gauge, Icon = "hard-drive", ShowIcon = false, Thickness = 3 },
                Click = Details(),
            }),
            new("disks", "Alle Laufwerke", "Jedes Laufwerk dieses Computers als Balken mit seinem Namen – C:, D: … (auf dem Mac die Volumes).", Computer, "hard-drive", new WidgetInput
            {
                Name = "Laufwerke", IntervalSeconds = 300,
                Values = [System(SystemMetric.Disk, "Laufwerke", new() { ShowLabel = true, WarningAbove = 85, CriticalAbove = 95 }, target: "*")],
                Look = new() { Visual = WidgetVisual.Bars, Icon = "hard-drive", ChartWidth = 40, Thickness = 4 },
                Click = Details(),
            }),
            new("disk-free", "Freier Platz", "Wie viel auf der Systemfestplatte frei ist – gelb unter 50 GB, rot unter 20 GB.", Computer, "hard-drive", new WidgetInput
            {
                Name = "Freier Platz", IntervalSeconds = 300,
                Values = [System(SystemMetric.DiskFree, "Frei", new() { Format = "{value} {unit} frei", Decimals = 0, LowIsBad = true, WarningAbove = 50, CriticalAbove = 20 })],
                Look = new() { Icon = "hard-drive" },
                Click = Details(),
            }),
            new("battery", "Akku", "Ladung des Akkus als Ring, Restzeit im Fenster. Gelb unter 25 %, rot unter 10 %.", Computer, "battery", new WidgetInput
            {
                Name = "Akku", IntervalSeconds = 60,
                Values = [System(SystemMetric.Battery, "Ladung", new() { LowIsBad = true, WarningAbove = 25, CriticalAbove = 10, Color = WidgetColor.Green })],
                Look = new() { Visual = WidgetVisual.Gauge, Icon = "battery", Thickness = 3 },
                Click = Details(),
            }),
            new("uptime", "Laufzeit", "Wie lange der Computer schon läuft.", Computer, "clock", new WidgetInput
            {
                Name = "Laufzeit", IntervalSeconds = 60,
                Values = [System(SystemMetric.Uptime, "Laufzeit")],
                Look = new() { Icon = "clock", IconColor = WidgetColor.Muted, Bold = false },
                Click = Details(),
            }),
            new("world-clock", "Weltzeit", "Die Uhrzeit einer anderen Zeitzone – zum Beispiel der Kollegen in New York.", Computer, "globe", new WidgetInput
            {
                Name = "New York", IntervalSeconds = 15,
                Values = [new WidgetValue { Label = "New York", Source = WidgetSource.Clock, Clock = new() { Format = "HH:mm", TimeZone = "America/New_York" } }],
                Look = new() { Icon = "globe", Label = "NY", IconColor = WidgetColor.Blue },
                Click = Details(),
            }),
            new("ping", "Ping", "Die Antwortzeit eines Servers als Säulen. Gelb ab 80 ms, rot ab 200 ms oder ohne Antwort.", Computer, "activity", new WidgetInput
            {
                Name = "Ping", IntervalSeconds = 5,
                Values = [new WidgetValue { Label = "1.1.1.1", Source = WidgetSource.Ping, Ping = new() { Host = "1.1.1.1" }, Look = new() { WarningAbove = 80, CriticalAbove = 200 } }],
                Look = new() { Visual = WidgetVisual.Graph, GraphStyle = GraphStyle.Columns, Icon = "activity", ChartWidth = 40, GraphPoints = 20 },
                Click = Details(),
            }),

            // ---- Home Assistant ---------------------------------------------------------------------------------------
            new("ha-light", "Licht", "Ein Licht als Schalter in der Leiste: ein Klick schaltet, im Fenster (Rechtsklick › Details) lässt es sich dimmen.", HomeAssistantCategory, "lightbulb", new WidgetInput
            {
                Name = "Licht Wohnzimmer", IntervalSeconds = 10,
                Values = [Entity("light.wohnzimmer", "Wohnzimmer", new() { Color = WidgetColor.Amber })],
                Look = new() { Visual = WidgetVisual.Switch, Icon = "lightbulb", IconColor = WidgetColor.Amber, Label = "Licht" },
                Click = new() { Kind = ActionKind.ToggleEntity },
            }, ConnectionKind.HomeAssistant),
            new("ha-switch", "Steckdose / Schalter", "Ein Schalter von Home Assistant: zeigt an/aus, ein Klick schaltet um.", HomeAssistantCategory, "power", new WidgetInput
            {
                Name = "Kaffeemaschine", IntervalSeconds = 10,
                Values = [Entity("switch.kaffeemaschine", "Kaffee", new() { Color = WidgetColor.Green })],
                Look = new() { Visual = WidgetVisual.Switch, Icon = "power", Label = "Kaffee" },
                Click = new() { Kind = ActionKind.ToggleEntity },
            }, ConnectionKind.HomeAssistant),
            new("ha-thermostat", "Thermostat", "Die Temperatur im Raum; im Fenster Soll-Temperatur mit − und + und der Modus (heizen, aus …).", HomeAssistantCategory, "thermometer", new WidgetInput
            {
                Name = "Thermostat", IntervalSeconds = 30,
                Values = [Entity("climate.wohnzimmer", "Wohnzimmer", new() { Decimals = 1 })],
                Look = new() { Icon = "thermometer", IconColor = WidgetColor.Red },
                Click = Details(),
            }, ConnectionKind.HomeAssistant),
            new("ha-room", "Raum", "Ein Raum (Bereich) von Home Assistant: Temperatur und Lichter in der Leiste, im Fenster alles darin zum Schalten, Dimmen und Einstellen.", HomeAssistantCategory, "home", new WidgetInput
            {
                Name = "Wohnzimmer", IntervalSeconds = 15,
                Values = [new WidgetValue { Label = "Wohnzimmer", Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Mode = HomeAssistantMode.Area, Area = "Wohnzimmer" } }],
                Look = new() { Icon = "home", IconColor = WidgetColor.Teal },
                Click = Details(),
                QuickActions = [new() { Kind = ActionKind.HomeAssistantDashboard, Label = "Dashboard", Icon = "dashboard", Target = "lovelace/0" }],
            }, ConnectionKind.HomeAssistant),
            new("ha-dashboard", "Dashboard", "Ein Klick öffnet ein Dashboard von Home Assistant in einem eigenen Fenster – angemeldet mit dem Token der Datenquelle.", HomeAssistantCategory, "dashboard", new WidgetInput
            {
                Name = "Home Assistant", IntervalSeconds = 30,
                Values = [new WidgetValue { Label = "Lichter an", Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Mode = HomeAssistantMode.Count, Domain = "light", CountedState = "on" }, Look = new() { Format = "{value}" } }],
                Look = new() { Icon = "home", Label = "HA" },
                Click = new() { Kind = ActionKind.HomeAssistantDashboard, Target = "lovelace/0", Width = 480, Height = 680 },
            }, ConnectionKind.HomeAssistant),
            new("ha-sensors", "Mehrere Sensoren", "Drei Sensoren derselben Datenquelle in einem Widget, jeder mit seinem Namen – z. B. Temperaturen in drei Räumen.", HomeAssistantCategory, "thermometer", new WidgetInput
            {
                Name = "Temperaturen", IntervalSeconds = 60,
                Values =
                [
                    Entity("sensor.wohnzimmer_temperatur", "Wohnen", new() { ShowLabel = true, Decimals = 1 }),
                    Entity("sensor.schlafzimmer_temperatur", "Schlafen", new() { ShowLabel = true, Decimals = 1 }),
                    Entity("sensor.aussen_temperatur", "Außen", new() { ShowLabel = true, Decimals = 1, Color = WidgetColor.Blue }),
                ],
                Look = new() { Icon = "thermometer", IconColor = WidgetColor.Teal },
                Click = Details(),
            }, ConnectionKind.HomeAssistant),
            new("ha-sensor", "Sensor", "Der Wert eines Sensors von Home Assistant (Temperatur, Luftfeuchte, CO₂ …) mit seiner Kurve.", HomeAssistantCategory, "activity", new WidgetInput
            {
                Name = "Luftfeuchte", IntervalSeconds = 60,
                Values = [Entity("sensor.wohnzimmer_luftfeuchte", "Luftfeuchte")],
                Look = new() { Visual = WidgetVisual.Graph, Icon = "activity", IconColor = WidgetColor.Teal, ChartWidth = 40 },
                Click = Details(),
            }, ConnectionKind.HomeAssistant),
            new("ha-lights", "Lichter an", "Wie viele Lichter in Home Assistant gerade an sind – im Fenster jedes zum Schalten, dazu „Alle aus“.", HomeAssistantCategory, "lightbulb", new WidgetInput
            {
                Name = "Home Assistant Lichter", IntervalSeconds = 15,
                Values = [new WidgetValue { Label = "Lichter", Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Mode = HomeAssistantMode.Count, Domain = "light", CountedState = "on" }, Look = new() { Format = "{value} Lichter an" } }],
                Look = new() { Icon = "lightbulb", IconColor = WidgetColor.Amber },
                Click = Details(),
                QuickActions = [new() { Kind = ActionKind.HomeAssistantService, Label = "Alle aus", Icon = "power", Target = "light.turn_off", Argument = "all" }, Refresh()],
            }, ConnectionKind.HomeAssistant),
            new("ha-energy-flow", "Energiefluss", "Das Energie-Dashboard von Home Assistant, so wie es dort eingerichtet ist – nichts einzustellen: Solar, Haus, Netz und Akku jetzt und heute, mit dem Fluss dazwischen.", HomeAssistantCategory, "zap", new WidgetInput
            {
                Name = "Energiefluss", IntervalSeconds = 10,
                Values = [new WidgetValue { Label = "Energie", Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Mode = HomeAssistantMode.Energy } }],
                Look = new() { Visual = WidgetVisual.Flow, Icon = "zap", IconColor = WidgetColor.Amber, ShowIcon = false },
                Click = Details(),
                QuickActions = [new() { Kind = ActionKind.HomeAssistantDashboard, Label = "Energie-Dashboard", Icon = "dashboard", Target = "energy", Width = 1100, Height = 760 }, Refresh()],
            }, ConnectionKind.HomeAssistant),
            new("ha-energy", "Energie", "Die Leistung mehrerer Steckdosen oder Zähler zusammen (W / kWh) – als Kurve.", HomeAssistantCategory, "zap", new WidgetInput
            {
                Name = "Stromverbrauch", IntervalSeconds = 15,
                Values = [new WidgetValue { Label = "Leistung", Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Mode = HomeAssistantMode.Sum, Entities = ["sensor.steckdose_buero_leistung", "sensor.steckdose_tv_leistung"] }, Look = new() { WarningAbove = 1500, CriticalAbove = 3000, Color = WidgetColor.Amber } }],
                Look = new() { Visual = WidgetVisual.Graph, Icon = "zap", IconColor = WidgetColor.Amber },
                Click = Details(),
            }, ConnectionKind.HomeAssistant),

            // ---- UniFi ------------------------------------------------------------------------------------------------
            new("unifi-wan", "WAN-Bandbreite", "Download und Upload deines Internetanschlusses von der UniFi-Konsole, übereinander – Status, IP und Latenz im Fenster.", UniFiCategory, "wifi", new WidgetInput
            {
                Name = "UniFi WAN", IntervalSeconds = 30,
                Values = [UniFi(UniFiMetric.WanUpload, "Upload", upload), UniFi(UniFiMetric.WanThroughput, "Download", download)],
                Look = new() { Visual = WidgetVisual.Stacked, Icon = "wifi", IconColor = WidgetColor.Blue, Compact = true },
                Click = Details(), QuickActions = [openUniFi, Refresh()],
            }, ConnectionKind.UniFi),
            new("unifi-clients", "Geräte im Netz", "Wie viele Geräte im WLAN und am Kabel sind.", UniFiCategory, "users", new WidgetInput
            {
                Name = "UniFi Geräte", IntervalSeconds = 60,
                Values = [UniFi(UniFiMetric.Clients, "Geräte")],
                Look = new() { Icon = "users", IconColor = WidgetColor.Blue },
                Click = Details(), QuickActions = [openUniFi],
            }, ConnectionKind.UniFi),
            new("unifi-status", "Internet-Status", "Ob das Internet läuft, mit der Latenz. Rot, wenn das WAN ausfällt.", UniFiCategory, "globe", new WidgetInput
            {
                Name = "Internet", IntervalSeconds = 30,
                Values = [UniFi(UniFiMetric.WanStatus, "Internet", new() { Color = WidgetColor.Green, WarningAbove = 60, CriticalAbove = 150 })],
                Look = new() { Icon = "globe" },
                Click = Details(), QuickActions = [openUniFi],
            }, ConnectionKind.UniFi),

            // ---- FRITZ!Box -------------------------------------------------------------------------------------------
            new("fritz-speed", "FRITZ!Box: Internet-Geschwindigkeit", "Download und Upload jetzt, übereinander neben ihrer Kurve – die Skala ist die Leitung. Ohne Anmeldung über den UPnP-Status der FRITZ!Box, sonst über ihren Online-Monitor.", FritzBoxCategory, "router", new WidgetInput
            {
                Name = "FRITZ!Box Internet", IntervalSeconds = 5,
                Values = [FritzBox(FritzBoxMetric.Throughput, "Internet")],
                Look = new() { Visual = WidgetVisual.Graph, GraphStyle = GraphStyle.Line, TextPlacement = TextPlacement.Beside, Icon = "router", ShowIcon = false, ChartWidth = 48, GraphPoints = 40, SharedScale = false, Compact = true },
                Click = Details(), QuickActions = [openFritzBox, Refresh()],
            }, ConnectionKind.FritzBox),
            new("fritz-guest", "FRITZ!Box: Gästenetz", "Das Gästenetz (WLAN) als Schalter in der Leiste: ein Klick schaltet es ein oder aus, sein Name steht im Fenster. Braucht einen FRITZ!Box-Benutzer mit dem Recht „FRITZ!Box Einstellungen“.", FritzBoxCategory, "wifi", new WidgetInput
            {
                Name = "Gästenetz", IntervalSeconds = 30,
                Values = [FritzBox(FritzBoxMetric.GuestWifi, "Gästenetz", new() { Color = WidgetColor.Green })],
                Look = new() { Visual = WidgetVisual.Switch, Icon = "wifi", IconColor = WidgetColor.Green, Label = "Gäste" },
                Click = new() { Kind = ActionKind.FritzBoxGuestNetwork, Target = "toggle" },
                QuickActions =
                [
                    new() { Kind = ActionKind.FritzBoxGuestNetwork, Label = "Gästenetz ein", Icon = "power", Target = "on" },
                    new() { Kind = ActionKind.FritzBoxGuestNetwork, Label = "Gästenetz aus", Icon = "x", Target = "off" },
                ],
            }, ConnectionKind.FritzBox),
            new("fritz-status", "FRITZ!Box: Internet-Status", "Ob die FRITZ!Box online ist – rot, wenn die Verbindung fehlt. Im Fenster: seit wann, und die IP-Adresse von außen.", FritzBoxCategory, "globe", new WidgetInput
            {
                Name = "Internet", IntervalSeconds = 30,
                Values = [FritzBox(FritzBoxMetric.InternetStatus, "Internet", new() { Color = WidgetColor.Green })],
                Look = new() { Icon = "globe" },
                Click = Details(), QuickActions = [openFritzBox],
            }, ConnectionKind.FritzBox),
            new("fritz-devices", "FRITZ!Box: Geräte online", "Wie viele Geräte gerade im Heimnetz sind – im Fenster WLAN und LAN getrennt. Braucht einen FRITZ!Box-Benutzer.", FritzBoxCategory, "users", new WidgetInput
            {
                Name = "Geräte online", IntervalSeconds = 60,
                Values = [FritzBox(FritzBoxMetric.Devices, "Geräte")],
                Look = new() { Icon = "users", IconColor = WidgetColor.Blue },
                Click = Details(), QuickActions = [openFritzBox],
            }, ConnectionKind.FritzBox),

            // ---- Web & APIs -------------------------------------------------------------------------------------------
            new("web-json", "REST-API (JSON)", "Ein Wert aus der JSON-Antwort einer beliebigen Adresse – Pfad wie data.temperature.", WebCategory, "globe", new WidgetInput
            {
                Name = "REST-Wert", IntervalSeconds = 60,
                Values = [Web("https://api.example.com/status", "data.value", "Wert")],
                Look = new() { Icon = "globe" },
                Click = Details(),
            }),
            new("weather", "Wetter", "Temperatur und Wind draußen von Open-Meteo (frei, ohne Schlüssel) – eine Abfrage, zwei Werte. Koordinaten in der Adresse anpassen.", WebCategory, "sun", new WidgetInput
            {
                Name = "Wetter", IntervalSeconds = 900,
                Values =
                [
                    Web("https://api.open-meteo.com/v1/forecast?latitude=52.52&longitude=13.41&current=temperature_2m,wind_speed_10m", "current.temperature_2m", "Temperatur", new() { Format = "{value} °C", Decimals = 0 }),
                    Web("https://api.open-meteo.com/v1/forecast?latitude=52.52&longitude=13.41&current=temperature_2m,wind_speed_10m", "current.wind_speed_10m", "Wind", new() { Format = "{value} km/h", Decimals = 0, Color = WidgetColor.Muted }),
                ],
                Look = new() { Icon = "sun", IconColor = WidgetColor.Amber },
                Click = Details(),
            }),
            new("github-build", "GitHub-Build", "Das Ergebnis des letzten GitHub-Actions-Laufs eines Repositorys (öffentlich ohne Token).", WebCategory, "git", new WidgetInput
            {
                Name = "Build", IntervalSeconds = 300,
                Values = [Web("https://api.github.com/repos/Real-TTX/ThixBar/actions/runs?per_page=1", "workflow_runs[0].conclusion", "Ergebnis")],
                Look = new() { Icon = "git", IconColor = WidgetColor.Violet, Label = "Build" },
                Click = new() { Kind = ActionKind.OpenUrl, Target = "https://github.com/Real-TTX/ThixBar/actions" },
            }),

            // ---- Scripts ----------------------------------------------------------------------------------------------
            new("ps-service", "Dienst-Status", "Ein PowerShell-Skript prüft einen Windows-Dienst und meldet sich grün oder rot – als Beispiel für eigene Skripte mit JSON-Ausgabe.", ScriptCategory, "terminal", new WidgetInput
            {
                Name = "Druckwarteschlange", Platforms = WidgetPlatforms.Windows, IntervalSeconds = 60,
                Values =
                [
                    Script(ScriptShell.PowerShell, """
                        # Ausgabe: eine Zeile Text – oder JSON mit text, value, unit, status (ok|warning|critical), icon, color, tooltip, details
                        $service = Get-Service -Name 'Spooler' -ErrorAction SilentlyContinue
                        if ($null -eq $service) {
                            '{"text": "kein Dienst", "status": "warning"}'
                        } elseif ($service.Status -eq 'Running') {
                            @{ text = 'läuft'; status = 'ok'; details = @{ Dienst = $service.DisplayName; Start = "$($service.StartType)" } } | ConvertTo-Json -Compress
                        } else {
                            @{ text = 'gestoppt'; status = 'critical'; details = @{ Dienst = $service.DisplayName } } | ConvertTo-Json -Compress
                        }
                        """, "Spooler"),
                ],
                Look = new() { Icon = "terminal", IconColor = WidgetColor.Violet, Label = "Spooler" },
                Click = Details(),
                QuickActions = [new() { Kind = ActionKind.RunScript, Label = "Neu starten", Icon = "refresh", Shell = ScriptShell.PowerShell, Code = "Restart-Service -Name 'Spooler'; 'Neu gestartet'" }],
            }),
            new("ps-values", "Mehrere Werte (Skript)", "Ein PowerShell-Skript liefert mehrere Werte auf einmal ({\"values\": [...]}) – jeder mit Namen, Wert und Einheit.", ScriptCategory, "terminal", new WidgetInput
            {
                Name = "Prozesse und Dienste", Platforms = WidgetPlatforms.Windows, IntervalSeconds = 60,
                Values =
                [
                    Script(ScriptShell.PowerShell, """
                        # Mehrere Werte: {"values": [{"label": "…", "value": 1, "unit": "…", "color": "green|#FF8800"}, …]}
                        @{ values = @(
                            @{ label = 'Prozesse'; value = (Get-Process).Count },
                            @{ label = 'Dienste'; value = (Get-Service | Where-Object Status -eq 'Running').Count; color = 'green' }
                        ) } | ConvertTo-Json -Depth 3 -Compress
                        """, "Werte", new() { ShowLabel = true }),
                ],
                Look = new() { Visual = WidgetVisual.Stacked, Icon = "terminal", IconColor = WidgetColor.Violet },
                Click = Details(),
            }),
            new("ps-value", "PowerShell-Wert", "Ein eigenes PowerShell-Skript, dessen Ausgabe (Zahl oder Text) das Widget zeigt.", ScriptCategory, "terminal", new WidgetInput
            {
                Name = "Prozesse", Platforms = WidgetPlatforms.Windows, IntervalSeconds = 30,
                Values = [Script(ScriptShell.PowerShell, "(Get-Process).Count", "Prozesse", new() { Format = "{value} Prozesse" })],
                Look = new() { Icon = "terminal", IconColor = WidgetColor.Violet },
                Click = Details(),
            }),
            new("shell-value", "Shell-Skript (Mac)", "Ein zsh-Skript auf dem Mac – hier der freie Platz der Startfestplatte.", ScriptCategory, "terminal", new WidgetInput
            {
                Name = "Frei auf dem Mac", Platforms = WidgetPlatforms.MacOS, IntervalSeconds = 300,
                Values = [Script(ScriptShell.Shell, "df -h / | awk 'NR==2 {print $4}'", "Frei")],
                Look = new() { Icon = "hard-drive", IconColor = WidgetColor.Violet, Label = "frei" },
                Click = Details(),
            }),
        ];
    }
}
