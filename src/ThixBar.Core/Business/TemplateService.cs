using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// The templates ("Vorlagen") a new widget starts from: this computer, Home Assistant, UniFi, FRITZ!Box, web services and scripts – each a ready widget
/// with its values, look, thresholds and actions. A template that reads from a data source takes the first one of its kind (the form lets the person
/// choose another, or asks for one when there is none).
/// </summary>
public static class TemplateService
{
    public static string Computer => T("Dieser Computer", "This computer");
    public const string HomeAssistantCategory = "Home Assistant";
    public const string UniFiCategory = "UniFi";
    public const string FritzBoxCategory = "FRITZ!Box";
    public const string WebCategory = "Web & APIs";
    public static string ScriptCategory => T("Skripte", "Scripts");

    private static IReadOnlyList<WidgetTemplate>? _german;
    private static IReadOnlyList<WidgetTemplate>? _english;

    /// <summary>The categories in the language in force (the filter of the templates page compares them with <see cref="WidgetTemplate.Category"/>).</summary>
    public static IReadOnlyList<string> Categories => [Computer, HomeAssistantCategory, UniFiCategory, FritzBoxCategory, WebCategory, ScriptCategory];

    /// <summary>Every template in the language in force: built once per language.</summary>
    public static IReadOnlyList<WidgetTemplate> All => IsGerman ? (_german ??= Build()) : (_english ??= Build());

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

    private static WidgetAction Refresh() => new() { Kind = ActionKind.Refresh, Label = T("Aktualisieren", "Refresh"), Icon = "refresh" };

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
        var openUniFi = new WidgetAction { Kind = ActionKind.OpenUrl, Label = T("Konsole öffnen", "Open console"), Icon = "external" };
        var openFritzBox = new WidgetAction { Kind = ActionKind.OpenUrl, Label = T("FRITZ!Box öffnen", "Open FRITZ!Box"), Icon = "external" };
        var download = new ValueLook { Icon = "arrow-down", Color = WidgetColor.Green };
        var upload = new ValueLook { Icon = "arrow-up", Color = WidgetColor.Blue };
        return
        [
            // ---- This computer ----------------------------------------------------------------------------------------
            new("cpu-load", T("CPU-Last", "CPU load"), T("Wie stark der Prozessor arbeitet – als Kurve mit dem Wert daneben, gelb ab 80 %, rot ab 95 %.", "How hard the processor works – as a graph with the value beside it, yellow from 80 %, red from 95 %."), Computer, "cpu", new WidgetInput
            {
                Name = "CPU", IntervalSeconds = 2,
                Values = [System(SystemMetric.CpuLoad, "CPU", new() { WarningAbove = 80, CriticalAbove = 95, Decimals = 0 })],
                Look = new() { Visual = WidgetVisual.Graph, GraphStyle = GraphStyle.Area, Icon = "cpu", ChartWidth = 44, GraphPoints = 30 },
                Click = Details(),
            }),
            new("system-overview", T("System auf einen Blick", "System at a glance"), T("CPU und Arbeitsspeicher als zwei Balken übereinander – mit Namen und Werten daneben.", "CPU and memory as two bars stacked – with names and values beside them."), Computer, "activity", new WidgetInput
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
            new("cpu-temperature", T("CPU-Temperatur", "CPU temperature"), T("Die Temperatur, die die Firmware meldet (Windows und Linux, ohne Treiber). Gelb ab 75 °C, rot ab 90 °C.", "The temperature the firmware reports (Windows and Linux, no driver). Yellow from 75 °C, red from 90 °C."), Computer, "thermometer", new WidgetInput
            {
                Name = T("CPU-Temperatur", "CPU temperature"), IntervalSeconds = 5,
                Values = [System(SystemMetric.CpuTemperature, T("Temperatur", "Temperature"), new() { WarningAbove = 75, CriticalAbove = 90, Decimals = 0 })],
                Look = new() { Icon = "thermometer", IconColor = WidgetColor.Amber },
                Click = Details(),
            }),
            new("memory", T("Arbeitsspeicher", "Memory"), T("Wie viel vom Arbeitsspeicher belegt ist – als Balken, belegt, frei und gesamt im Fenster.", "How much of the memory is used – as a bar; used, free and total in the window."), Computer, "memory", new WidgetInput
            {
                Name = T("Arbeitsspeicher", "Memory"), IntervalSeconds = 5,
                Values = [System(SystemMetric.Memory, T("Belegt", "Used"), new() { WarningAbove = 85, CriticalAbove = 95, Decimals = 0 })],
                Look = new() { Visual = WidgetVisual.Bars, Icon = "memory", IconColor = WidgetColor.Violet, Thickness = 6, ChartWidth = 40 },
                Click = Details(),
            }),
            new("network", T("Netzwerk", "Network"), T("Download und Upload aller Adapter in Mbit/s – übereinander mit Pfeilen, so springt nichts daneben.", "Download and upload of every adapter in Mbit/s – stacked with arrows, so nothing beside them jumps."), Computer, "arrow-up-down", new WidgetInput
            {
                Name = T("Netzwerk", "Network"), IntervalSeconds = 2,
                Values = [System(SystemMetric.NetworkUp, "Upload", upload), System(SystemMetric.Network, "Download", download)],
                Look = new() { Visual = WidgetVisual.Stacked, Icon = "arrow-up-down", ShowIcon = false, Compact = true },
                Click = Details(),
            }),
            new("network-graph", T("Netzwerk-Kurve", "Network graph"), T("Download und Upload als zwei Kurven – die Werte daneben.", "Download and upload as two graphs – the values beside them."), Computer, "activity", new WidgetInput
            {
                Name = T("Netzwerk-Kurve", "Network graph"), IntervalSeconds = 2,
                Values = [System(SystemMetric.Network, "Download", download), System(SystemMetric.NetworkUp, "Upload", upload)],
                Look = new() { Visual = WidgetVisual.Graph, GraphStyle = GraphStyle.Line, Icon = "arrow-up-down", ShowIcon = false, ChartWidth = 56, GraphPoints = 40, SharedScale = true },
                Click = Details(),
            }),
            new("disk", T("Systemlaufwerk", "System drive"), T("Wie voll die Systemfestplatte ist – als Ring. Gelb ab 85 %, rot ab 95 %.", "How full the system disk is – as a gauge. Yellow from 85 %, red from 95 %."), Computer, "hard-drive", new WidgetInput
            {
                Name = T("Systemlaufwerk", "System drive"), IntervalSeconds = 300,
                Values = [System(SystemMetric.Disk, T("Belegt", "Used"), new() { WarningAbove = 85, CriticalAbove = 95 })],
                Look = new() { Visual = WidgetVisual.Gauge, Icon = "hard-drive", ShowIcon = false, Thickness = 3 },
                Click = Details(),
            }),
            new("disks", T("Alle Laufwerke", "Every drive"), T("Jedes Laufwerk dieses Computers als Balken mit seinem Namen – C:, D: … (auf dem Mac die Volumes).", "Every drive of this computer as a bar with its name – C:, D: … (on the Mac the volumes)."), Computer, "hard-drive", new WidgetInput
            {
                Name = T("Laufwerke", "Drives"), IntervalSeconds = 300,
                Values = [System(SystemMetric.Disk, T("Laufwerke", "Drives"), new() { ShowLabel = true, WarningAbove = 85, CriticalAbove = 95 }, target: "*")],
                Look = new() { Visual = WidgetVisual.Bars, Icon = "hard-drive", ChartWidth = 40, Thickness = 4 },
                Click = Details(),
            }),
            new("disk-free", T("Freier Platz", "Free space"), T("Wie viel auf der Systemfestplatte frei ist – gelb unter 50 GB, rot unter 20 GB.", "How much of the system disk is free – yellow below 50 GB, red below 20 GB."), Computer, "hard-drive", new WidgetInput
            {
                Name = T("Freier Platz", "Free space"), IntervalSeconds = 300,
                Values = [System(SystemMetric.DiskFree, T("Frei", "Free"), new() { Format = T("{value} {unit} frei", "{value} {unit} free"), Decimals = 0, LowIsBad = true, WarningAbove = 50, CriticalAbove = 20 })],
                Look = new() { Icon = "hard-drive" },
                Click = Details(),
            }),
            new("battery", T("Akku", "Battery"), T("Ladung des Akkus als Ring, Restzeit im Fenster. Gelb unter 25 %, rot unter 10 %.", "The charge of the battery as a gauge, the time left in the window. Yellow below 25 %, red below 10 %."), Computer, "battery", new WidgetInput
            {
                Name = T("Akku", "Battery"), IntervalSeconds = 60,
                Values = [System(SystemMetric.Battery, T("Ladung", "Charge"), new() { LowIsBad = true, WarningAbove = 25, CriticalAbove = 10, Color = WidgetColor.Green })],
                Look = new() { Visual = WidgetVisual.Gauge, Icon = "battery", Thickness = 3 },
                Click = Details(),
            }),
            new("uptime", T("Laufzeit", "Uptime"), T("Wie lange der Computer schon läuft.", "How long the computer has been running."), Computer, "clock", new WidgetInput
            {
                Name = T("Laufzeit", "Uptime"), IntervalSeconds = 60,
                Values = [System(SystemMetric.Uptime, T("Laufzeit", "Uptime"))],
                Look = new() { Icon = "clock", IconColor = WidgetColor.Muted, Bold = false },
                Click = Details(),
            }),
            new("world-clock", T("Weltzeit", "World clock"), T("Die Uhrzeit einer anderen Zeitzone – zum Beispiel der Kollegen in New York.", "The time of another time zone – for example of your colleagues in New York."), Computer, "globe", new WidgetInput
            {
                Name = "New York", IntervalSeconds = 15,
                Values = [new WidgetValue { Label = "New York", Source = WidgetSource.Clock, Clock = new() { Format = "HH:mm", TimeZone = "America/New_York" } }],
                Look = new() { Icon = "globe", Label = "NY", IconColor = WidgetColor.Blue },
                Click = Details(),
            }),
            new("ping", "Ping", T("Die Antwortzeit eines Servers als Säulen. Gelb ab 80 ms, rot ab 200 ms oder ohne Antwort.", "The response time of a server as columns. Yellow from 80 ms, red from 200 ms or without an answer."), Computer, "activity", new WidgetInput
            {
                Name = "Ping", IntervalSeconds = 5,
                Values = [new WidgetValue { Label = "1.1.1.1", Source = WidgetSource.Ping, Ping = new() { Host = "1.1.1.1" }, Look = new() { WarningAbove = 80, CriticalAbove = 200 } }],
                Look = new() { Visual = WidgetVisual.Graph, GraphStyle = GraphStyle.Columns, Icon = "activity", ChartWidth = 40, GraphPoints = 20 },
                Click = Details(),
            }),

            // ---- Home Assistant ---------------------------------------------------------------------------------------
            new("ha-light", T("Licht", "Light"), T("Ein Licht als Schalter in der Leiste: ein Klick schaltet, im Fenster (Rechtsklick › Details) lässt es sich dimmen.", "A light as a switch in the bar: a click switches it, in the window (right-click › Details) you can dim it."), HomeAssistantCategory, "lightbulb", new WidgetInput
            {
                Name = T("Licht Wohnzimmer", "Living room light"), IntervalSeconds = 10,
                Values = [Entity("light.wohnzimmer", T("Wohnzimmer", "Living room"), new() { Color = WidgetColor.Amber })],
                Look = new() { Visual = WidgetVisual.Switch, Icon = "lightbulb", IconColor = WidgetColor.Amber, Label = T("Licht", "Light") },
                Click = new() { Kind = ActionKind.ToggleEntity },
            }, ConnectionKind.HomeAssistant),
            new("ha-switch", T("Steckdose / Schalter", "Plug / switch"), T("Ein Schalter von Home Assistant: zeigt an/aus, ein Klick schaltet um.", "A switch of Home Assistant: shows on/off, a click toggles it."), HomeAssistantCategory, "power", new WidgetInput
            {
                Name = T("Kaffeemaschine", "Coffee machine"), IntervalSeconds = 10,
                Values = [Entity("switch.kaffeemaschine", T("Kaffee", "Coffee"), new() { Color = WidgetColor.Green })],
                Look = new() { Visual = WidgetVisual.Switch, Icon = "power", Label = T("Kaffee", "Coffee") },
                Click = new() { Kind = ActionKind.ToggleEntity },
            }, ConnectionKind.HomeAssistant),
            new("ha-thermostat", "Thermostat", T("Die Temperatur im Raum; im Fenster Soll-Temperatur mit − und + und der Modus (heizen, aus …).", "The temperature in the room; in the window the target temperature with − and + and the mode (heat, off …)."), HomeAssistantCategory, "thermometer", new WidgetInput
            {
                Name = "Thermostat", IntervalSeconds = 30,
                Values = [Entity("climate.wohnzimmer", T("Wohnzimmer", "Living room"), new() { Decimals = 1 })],
                Look = new() { Icon = "thermometer", IconColor = WidgetColor.Red },
                Click = Details(),
            }, ConnectionKind.HomeAssistant),
            new("ha-room", T("Raum", "Room"), T("Ein Raum (Bereich) von Home Assistant: Temperatur und Lichter in der Leiste, im Fenster alles darin zum Schalten, Dimmen und Einstellen.", "A room (area) of Home Assistant: temperature and lights in the bar, in the window everything in it to switch, dim and set."), HomeAssistantCategory, "home", new WidgetInput
            {
                Name = T("Wohnzimmer", "Living room"), IntervalSeconds = 15,
                Values = [new WidgetValue { Label = T("Wohnzimmer", "Living room"), Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Mode = HomeAssistantMode.Area, Area = "Wohnzimmer" } }],
                Look = new() { Icon = "home", IconColor = WidgetColor.Teal },
                Click = Details(),
                QuickActions = [new() { Kind = ActionKind.HomeAssistantDashboard, Label = "Dashboard", Icon = "dashboard", Target = "lovelace/0" }],
            }, ConnectionKind.HomeAssistant),
            new("ha-dashboard", "Dashboard", T("Ein Klick öffnet ein Dashboard von Home Assistant in einem eigenen Fenster – angemeldet mit dem Token der Datenquelle.", "A click opens a dashboard of Home Assistant in a window of its own – signed in with the token of the data source."), HomeAssistantCategory, "dashboard", new WidgetInput
            {
                Name = "Home Assistant", IntervalSeconds = 30,
                Values = [new WidgetValue { Label = T("Lichter an", "Lights on"), Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Mode = HomeAssistantMode.Count, Domain = "light", CountedState = "on" }, Look = new() { Format = "{value}" } }],
                Look = new() { Icon = "home", Label = "HA" },
                Click = new() { Kind = ActionKind.HomeAssistantDashboard, Target = "lovelace/0", Width = 480, Height = 680 },
            }, ConnectionKind.HomeAssistant),
            new("ha-sensors", T("Mehrere Sensoren", "Several sensors"), T("Drei Sensoren derselben Datenquelle in einem Widget, jeder mit seinem Namen – z. B. Temperaturen in drei Räumen.", "Three sensors of the same data source in one widget, each with its name – e.g. temperatures in three rooms."), HomeAssistantCategory, "thermometer", new WidgetInput
            {
                Name = T("Temperaturen", "Temperatures"), IntervalSeconds = 60,
                Values =
                [
                    Entity("sensor.wohnzimmer_temperatur", T("Wohnen", "Living"), new() { ShowLabel = true, Decimals = 1 }),
                    Entity("sensor.schlafzimmer_temperatur", T("Schlafen", "Bedroom"), new() { ShowLabel = true, Decimals = 1 }),
                    Entity("sensor.aussen_temperatur", T("Außen", "Outside"), new() { ShowLabel = true, Decimals = 1, Color = WidgetColor.Blue }),
                ],
                Look = new() { Icon = "thermometer", IconColor = WidgetColor.Teal },
                Click = Details(),
            }, ConnectionKind.HomeAssistant),
            new("ha-sensor", "Sensor", T("Der Wert eines Sensors von Home Assistant (Temperatur, Luftfeuchte, CO₂ …) mit seiner Kurve.", "The value of a sensor of Home Assistant (temperature, humidity, CO₂ …) with its graph."), HomeAssistantCategory, "activity", new WidgetInput
            {
                Name = T("Luftfeuchte", "Humidity"), IntervalSeconds = 60,
                Values = [Entity("sensor.wohnzimmer_luftfeuchte", T("Luftfeuchte", "Humidity"))],
                Look = new() { Visual = WidgetVisual.Graph, Icon = "activity", IconColor = WidgetColor.Teal, ChartWidth = 40 },
                Click = Details(),
            }, ConnectionKind.HomeAssistant),
            new("ha-lights", T("Lichter an", "Lights on"), T("Wie viele Lichter in Home Assistant gerade an sind – im Fenster jedes zum Schalten, dazu „Alle aus“.", "How many lights in Home Assistant are on now – in the window each one to switch, and “All off”."), HomeAssistantCategory, "lightbulb", new WidgetInput
            {
                Name = T("Home Assistant Lichter", "Home Assistant lights"), IntervalSeconds = 15,
                Values = [new WidgetValue { Label = T("Lichter", "Lights"), Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Mode = HomeAssistantMode.Count, Domain = "light", CountedState = "on" }, Look = new() { Format = T("{value} Lichter an", "{value} lights on") } }],
                Look = new() { Icon = "lightbulb", IconColor = WidgetColor.Amber },
                Click = Details(),
                QuickActions = [new() { Kind = ActionKind.HomeAssistantService, Label = T("Alle aus", "All off"), Icon = "power", Target = "light.turn_off", Argument = "all" }, Refresh()],
            }, ConnectionKind.HomeAssistant),
            new("ha-energy-flow", T("Energiefluss", "Energy flow"), T("Das Energie-Dashboard von Home Assistant, so wie es dort eingerichtet ist – nichts einzustellen: Solar, Haus, Netz und Akku jetzt und heute, mit dem Fluss dazwischen.", "The energy dashboard of Home Assistant, as it is set up there – nothing to set: solar, home, grid and battery now and today, with the flow between them."), HomeAssistantCategory, "zap", new WidgetInput
            {
                Name = T("Energiefluss", "Energy flow"), IntervalSeconds = 10,
                Values = [new WidgetValue { Label = T("Energie", "Energy"), Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Mode = HomeAssistantMode.Energy } }],
                Look = new() { Visual = WidgetVisual.Flow, Icon = "zap", IconColor = WidgetColor.Amber, ShowIcon = false },
                Click = Details(),
                QuickActions = [new() { Kind = ActionKind.HomeAssistantDashboard, Label = T("Energie-Dashboard", "Energy dashboard"), Icon = "dashboard", Target = "energy", Width = 1100, Height = 760 }, Refresh()],
            }, ConnectionKind.HomeAssistant),
            new("ha-energy", T("Energie", "Energy"), T("Die Leistung mehrerer Steckdosen oder Zähler zusammen (W / kWh) – als Kurve.", "The power of several plugs or meters together (W / kWh) – as a graph."), HomeAssistantCategory, "zap", new WidgetInput
            {
                Name = T("Stromverbrauch", "Power use"), IntervalSeconds = 15,
                Values = [new WidgetValue { Label = T("Leistung", "Power"), Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Mode = HomeAssistantMode.Sum, Entities = ["sensor.steckdose_buero_leistung", "sensor.steckdose_tv_leistung"] }, Look = new() { WarningAbove = 1500, CriticalAbove = 3000, Color = WidgetColor.Amber } }],
                Look = new() { Visual = WidgetVisual.Graph, Icon = "zap", IconColor = WidgetColor.Amber },
                Click = Details(),
            }, ConnectionKind.HomeAssistant),

            // ---- UniFi ------------------------------------------------------------------------------------------------
            new("unifi-wan", T("WAN-Bandbreite", "WAN bandwidth"), T("Download und Upload deines Internetanschlusses von der UniFi-Konsole, übereinander – Status, IP und Latenz im Fenster.", "Download and upload of your internet connection from the UniFi console, stacked – status, IP and latency in the window."), UniFiCategory, "wifi", new WidgetInput
            {
                Name = "UniFi WAN", IntervalSeconds = 30,
                Values = [UniFi(UniFiMetric.WanUpload, "Upload", upload), UniFi(UniFiMetric.WanThroughput, "Download", download)],
                Look = new() { Visual = WidgetVisual.Stacked, Icon = "wifi", IconColor = WidgetColor.Blue, Compact = true },
                Click = Details(), QuickActions = [openUniFi, Refresh()],
            }, ConnectionKind.UniFi),
            new("unifi-clients", T("Geräte im Netz", "Devices on the network"), T("Wie viele Geräte im WLAN und am Kabel sind.", "How many devices are on Wi-Fi and on cable."), UniFiCategory, "users", new WidgetInput
            {
                Name = T("UniFi Geräte", "UniFi devices"), IntervalSeconds = 60,
                Values = [UniFi(UniFiMetric.Clients, T("Geräte", "Devices"))],
                Look = new() { Icon = "users", IconColor = WidgetColor.Blue },
                Click = Details(), QuickActions = [openUniFi],
            }, ConnectionKind.UniFi),
            new("unifi-status", T("Internet-Status", "Internet status"), T("Ob das Internet läuft, mit der Latenz. Rot, wenn das WAN ausfällt.", "Whether the internet works, with the latency. Red when the WAN fails."), UniFiCategory, "globe", new WidgetInput
            {
                Name = "Internet", IntervalSeconds = 30,
                Values = [UniFi(UniFiMetric.WanStatus, "Internet", new() { Color = WidgetColor.Green, WarningAbove = 60, CriticalAbove = 150 })],
                Look = new() { Icon = "globe" },
                Click = Details(), QuickActions = [openUniFi],
            }, ConnectionKind.UniFi),

            // ---- FRITZ!Box -------------------------------------------------------------------------------------------
            new("fritz-speed", T("FRITZ!Box: Internet-Geschwindigkeit", "FRITZ!Box: internet speed"), T("Download und Upload jetzt, übereinander neben ihrer Kurve – die Skala ist die Leitung. Ohne Anmeldung über den UPnP-Status der FRITZ!Box, sonst über ihren Online-Monitor.", "Download and upload now, stacked beside their graph – the scale is the line. Without sign-in through the UPnP status of the FRITZ!Box, else through its online monitor."), FritzBoxCategory, "router", new WidgetInput
            {
                Name = "FRITZ!Box Internet", IntervalSeconds = 5,
                Values = [FritzBox(FritzBoxMetric.Throughput, "Internet")],
                Look = new() { Visual = WidgetVisual.Graph, GraphStyle = GraphStyle.Line, TextPlacement = TextPlacement.Beside, Icon = "router", ShowIcon = false, ChartWidth = 48, GraphPoints = 40, SharedScale = false, Compact = true },
                Click = Details(), QuickActions = [openFritzBox, Refresh()],
            }, ConnectionKind.FritzBox),
            new("fritz-guest", T("FRITZ!Box: Gästenetz", "FRITZ!Box: guest network"), T("Das Gästenetz (WLAN) als Schalter in der Leiste: ein Klick schaltet es ein oder aus, sein Name steht im Fenster. Braucht einen FRITZ!Box-Benutzer mit dem Recht „FRITZ!Box Einstellungen“.", "The guest network (Wi-Fi) as a switch in the bar: a click turns it on or off, its name is in the window. Needs a FRITZ!Box user with the right “FRITZ!Box Settings”."), FritzBoxCategory, "wifi", new WidgetInput
            {
                Name = T("Gästenetz", "Guest network"), IntervalSeconds = 30,
                Values = [FritzBox(FritzBoxMetric.GuestWifi, T("Gästenetz", "Guest network"), new() { Color = WidgetColor.Green })],
                Look = new() { Visual = WidgetVisual.Switch, Icon = "wifi", IconColor = WidgetColor.Green, Label = T("Gäste", "Guests") },
                Click = new() { Kind = ActionKind.FritzBoxGuestNetwork, Target = "toggle" },
                QuickActions =
                [
                    new() { Kind = ActionKind.FritzBoxGuestNetwork, Label = T("Gästenetz ein", "Guest network on"), Icon = "power", Target = "on" },
                    new() { Kind = ActionKind.FritzBoxGuestNetwork, Label = T("Gästenetz aus", "Guest network off"), Icon = "x", Target = "off" },
                ],
            }, ConnectionKind.FritzBox),
            new("fritz-status", T("FRITZ!Box: Internet-Status", "FRITZ!Box: internet status"), T("Ob die FRITZ!Box online ist – rot, wenn die Verbindung fehlt. Im Fenster: seit wann, und die IP-Adresse von außen.", "Whether the FRITZ!Box is online – red when the connection is missing. In the window: since when, and the external IP address."), FritzBoxCategory, "globe", new WidgetInput
            {
                Name = "Internet", IntervalSeconds = 30,
                Values = [FritzBox(FritzBoxMetric.InternetStatus, "Internet", new() { Color = WidgetColor.Green })],
                Look = new() { Icon = "globe" },
                Click = Details(), QuickActions = [openFritzBox],
            }, ConnectionKind.FritzBox),
            new("fritz-devices", T("FRITZ!Box: Geräte online", "FRITZ!Box: devices online"), T("Wie viele Geräte gerade im Heimnetz sind – im Fenster WLAN und LAN getrennt. Braucht einen FRITZ!Box-Benutzer.", "How many devices are on the home network now – in the window Wi-Fi and LAN apart. Needs a FRITZ!Box user."), FritzBoxCategory, "users", new WidgetInput
            {
                Name = T("Geräte online", "Devices online"), IntervalSeconds = 60,
                Values = [FritzBox(FritzBoxMetric.Devices, T("Geräte", "Devices"))],
                Look = new() { Icon = "users", IconColor = WidgetColor.Blue },
                Click = Details(), QuickActions = [openFritzBox],
            }, ConnectionKind.FritzBox),

            // ---- Web & APIs -------------------------------------------------------------------------------------------
            new("web-json", T("REST-API (JSON)", "REST API (JSON)"), T("Ein Wert aus der JSON-Antwort einer beliebigen Adresse – Pfad wie data.temperature.", "A value from the JSON answer of any address – a path like data.temperature."), WebCategory, "globe", new WidgetInput
            {
                Name = T("REST-Wert", "REST value"), IntervalSeconds = 60,
                Values = [Web("https://api.example.com/status", "data.value", T("Wert", "Value"))],
                Look = new() { Icon = "globe" },
                Click = Details(),
            }),
            new("weather", T("Wetter", "Weather"), T("Temperatur und Wind draußen von Open-Meteo (frei, ohne Schlüssel) – eine Abfrage, zwei Werte. Koordinaten in der Adresse anpassen.", "Temperature and wind outside from Open-Meteo (free, no key) – one request, two values. Adjust the coordinates in the address."), WebCategory, "sun", new WidgetInput
            {
                Name = T("Wetter", "Weather"), IntervalSeconds = 900,
                Values =
                [
                    Web("https://api.open-meteo.com/v1/forecast?latitude=52.52&longitude=13.41&current=temperature_2m,wind_speed_10m", "current.temperature_2m", T("Temperatur", "Temperature"), new() { Format = "{value} °C", Decimals = 0 }),
                    Web("https://api.open-meteo.com/v1/forecast?latitude=52.52&longitude=13.41&current=temperature_2m,wind_speed_10m", "current.wind_speed_10m", "Wind", new() { Format = "{value} km/h", Decimals = 0, Color = WidgetColor.Muted }),
                ],
                Look = new() { Icon = "sun", IconColor = WidgetColor.Amber },
                Click = Details(),
            }),
            new("github-build", T("GitHub-Build", "GitHub build"), T("Das Ergebnis des letzten GitHub-Actions-Laufs eines Repositorys (öffentlich ohne Token).", "The result of the last GitHub Actions run of a repository (public without a token)."), WebCategory, "git", new WidgetInput
            {
                Name = "Build", IntervalSeconds = 300,
                Values = [Web("https://api.github.com/repos/Real-TTX/ThixBar/actions/runs?per_page=1", "workflow_runs[0].conclusion", T("Ergebnis", "Result"))],
                Look = new() { Icon = "git", IconColor = WidgetColor.Violet, Label = "Build" },
                Click = new() { Kind = ActionKind.OpenUrl, Target = "https://github.com/Real-TTX/ThixBar/actions" },
            }),

            // ---- Scripts ----------------------------------------------------------------------------------------------
            new("ps-service", T("Dienst-Status", "Service status"), T("Ein PowerShell-Skript prüft einen Windows-Dienst und meldet sich grün oder rot – als Beispiel für eigene Skripte mit JSON-Ausgabe.", "A PowerShell script checks a Windows service and reports green or red – as an example for your own scripts with JSON output."), ScriptCategory, "terminal", new WidgetInput
            {
                Name = T("Druckwarteschlange", "Print spooler"), Platforms = WidgetPlatforms.Windows, IntervalSeconds = 60,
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
                QuickActions = [new() { Kind = ActionKind.RunScript, Label = T("Neu starten", "Restart"), Icon = "refresh", Shell = ScriptShell.PowerShell, Code = "Restart-Service -Name 'Spooler'; 'Neu gestartet'" }],
            }),
            new("ps-values", T("Mehrere Werte (Skript)", "Several values (script)"), T("Ein PowerShell-Skript liefert mehrere Werte auf einmal ({\"values\": [...]}) – jeder mit Namen, Wert und Einheit.", "A PowerShell script returns several values at once ({\"values\": [...]}) – each with name, value and unit."), ScriptCategory, "terminal", new WidgetInput
            {
                Name = T("Prozesse und Dienste", "Processes and services"), Platforms = WidgetPlatforms.Windows, IntervalSeconds = 60,
                Values =
                [
                    Script(ScriptShell.PowerShell, """
                        # Mehrere Werte: {"values": [{"label": "…", "value": 1, "unit": "…", "color": "green|#FF8800"}, …]}
                        @{ values = @(
                            @{ label = 'Prozesse'; value = (Get-Process).Count },
                            @{ label = 'Dienste'; value = (Get-Service | Where-Object Status -eq 'Running').Count; color = 'green' }
                        ) } | ConvertTo-Json -Depth 3 -Compress
                        """, T("Werte", "Values"), new() { ShowLabel = true }),
                ],
                Look = new() { Visual = WidgetVisual.Stacked, Icon = "terminal", IconColor = WidgetColor.Violet },
                Click = Details(),
            }),
            new("ps-value", T("PowerShell-Wert", "PowerShell value"), T("Ein eigenes PowerShell-Skript, dessen Ausgabe (Zahl oder Text) das Widget zeigt.", "A PowerShell script of your own whose output (number or text) the widget shows."), ScriptCategory, "terminal", new WidgetInput
            {
                Name = T("Prozesse", "Processes"), Platforms = WidgetPlatforms.Windows, IntervalSeconds = 30,
                Values = [Script(ScriptShell.PowerShell, "(Get-Process).Count", T("Prozesse", "Processes"), new() { Format = T("{value} Prozesse", "{value} processes") })],
                Look = new() { Icon = "terminal", IconColor = WidgetColor.Violet },
                Click = Details(),
            }),
            new("shell-value", T("Shell-Skript (Mac)", "Shell script (Mac)"), T("Ein zsh-Skript auf dem Mac – hier der freie Platz der Startfestplatte.", "A zsh script on the Mac – here the free space of the startup disk."), ScriptCategory, "terminal", new WidgetInput
            {
                Name = T("Frei auf dem Mac", "Free on the Mac"), Platforms = WidgetPlatforms.MacOS, IntervalSeconds = 300,
                Values = [Script(ScriptShell.Shell, "df -h / | awk 'NR==2 {print $4}'", T("Frei", "Free"))],
                Look = new() { Icon = "hard-drive", IconColor = WidgetColor.Violet, Label = T("frei", "free") },
                Click = Details(),
            }),
        ];
    }
}
