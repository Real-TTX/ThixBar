using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// The templates ("Vorlagen") a new widget starts from: this computer, Home Assistant, UniFi, web services and scripts – each a ready widget
/// with source, look, thresholds and actions. A template that reads from a data source takes the first one of its kind (the form lets the person
/// choose another, or asks for one when there is none).
/// </summary>
public static class TemplateService
{
    public const string Computer = "Dieser Computer";
    public const string HomeAssistantCategory = "Home Assistant";
    public const string UniFiCategory = "UniFi";
    public const string WebCategory = "Web & APIs";
    public const string ScriptCategory = "Skripte";

    public static readonly IReadOnlyList<string> Categories = [Computer, HomeAssistantCategory, UniFiCategory, WebCategory, ScriptCategory];

    public static IReadOnlyList<WidgetTemplate> All { get; } = Build();

    public static WidgetTemplate? Find(string id) => All.FirstOrDefault(template => template.Id == id);

    /// <summary>The templates that make sense on this system (a PowerShell script of Windows is not offered on a Mac).</summary>
    public static IReadOnlyList<WidgetTemplate> ForThisSystem() => All.Where(template => template.Widget.Platforms switch
    {
        WidgetPlatforms.Windows => OperatingSystem.IsWindows(),
        WidgetPlatforms.MacOS => OperatingSystem.IsMacOS(),
        _ => true,
    }).ToList();

    /// <summary>The form's input for a new widget from a template: a free name, the first data source of the kind it needs.</summary>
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

        return kind switch
        {
            ConnectionKind.HomeAssistant => input with { HomeAssistant = input.HomeAssistant with { ConnectionId = connection.Id } },
            ConnectionKind.UniFi => input with
            {
                UniFi = input.UniFi with { ConnectionId = connection.Id },
                QuickActions = input.QuickActions.Select(action => action.Kind == ActionKind.OpenUrl && action.Target.Length == 0 ? action with { Target = connection.Url } : action).ToList(),
                Click = input.Click.Kind == ActionKind.OpenUrl && input.Click.Target.Length == 0 ? input.Click with { Target = connection.Url } : input.Click,
            },
            _ => input with { Web = input.Web with { ConnectionId = connection.Id } },
        };
    }

    /// <summary>How many widgets were made from a template (the templates page shows it).</summary>
    public static int UsedBy(string templateId) => WidgetService.List().Count(widget => widget.TemplateId == templateId);

    private static WidgetAction Details() => new() { Kind = ActionKind.ShowDetails };

    private static WidgetAction Refresh() => new() { Kind = ActionKind.Refresh, Label = "Aktualisieren", Icon = "refresh" };

    private static List<WidgetTemplate> Build()
    {
        var openUniFi = new WidgetAction { Kind = ActionKind.OpenUrl, Label = "UniFi öffnen", Icon = "external" };
        return
        [
            // ---- This computer ----------------------------------------------------------------------------------------
            new("cpu-load", "CPU-Last", "Wie stark der Prozessor gerade arbeitet – mit Kurve und Warnung ab 80 %.", Computer, "cpu", new WidgetInput
            {
                Name = "CPU-Last", Source = WidgetSource.System, System = new() { Metric = SystemMetric.CpuLoad }, IntervalSeconds = 3,
                Look = new() { Icon = "cpu", Label = "CPU", WarningAbove = 80, CriticalAbove = 95, ShowSparkline = true },
                Click = Details(), QuickActions = [Refresh()],
            }),
            new("cpu-temperature", "CPU-Temperatur", "Die Temperatur, die die Firmware meldet (Windows, ohne Treiber). Gelb ab 75 °C, rot ab 90 °C.", Computer, "thermometer", new WidgetInput
            {
                Name = "CPU-Temperatur", Source = WidgetSource.System, System = new() { Metric = SystemMetric.CpuTemperature }, IntervalSeconds = 10, Platforms = WidgetPlatforms.Windows,
                Look = new() { Icon = "cpu", Label = "CPU", ValueColor = WidgetColor.Green, WarningAbove = 75, CriticalAbove = 90 },
                Click = Details(),
            }),
            new("memory", "Arbeitsspeicher", "Wie viel vom Arbeitsspeicher belegt ist – mit belegt, frei und gesamt im Fenster.", Computer, "memory", new WidgetInput
            {
                Name = "Arbeitsspeicher", Source = WidgetSource.System, System = new() { Metric = SystemMetric.Memory }, IntervalSeconds = 5,
                Look = new() { Icon = "memory", Label = "RAM", ValueColor = WidgetColor.Green, WarningAbove = 85, CriticalAbove = 95 },
                Click = Details(),
            }),
            new("network", "Netzwerk", "Download und Upload aller Adapter in Mbit/s – grün und blau, mit Kurve im Fenster.", Computer, "arrow-up-down", new WidgetInput
            {
                Name = "Netzwerk", Source = WidgetSource.System, System = new() { Metric = SystemMetric.Network }, IntervalSeconds = 2,
                Look = new() { Icon = "arrow-up-down", ValueColor = WidgetColor.Green, SecondColor = WidgetColor.Blue, Compact = true },
                Click = Details(),
            }),
            new("disk", "Speicherplatz", "Wie voll die Systemfestplatte ist. Gelb ab 85 %, rot ab 95 %.", Computer, "hard-drive", new WidgetInput
            {
                Name = "Speicherplatz", Source = WidgetSource.System, System = new() { Metric = SystemMetric.Disk }, IntervalSeconds = 300,
                Look = new() { Icon = "hard-drive", WarningAbove = 85, CriticalAbove = 95 },
                Click = Details(),
            }),
            new("battery", "Akku", "Ladung des Akkus, Restzeit im Fenster. Gelb unter 25 %, rot unter 10 %.", Computer, "battery", new WidgetInput
            {
                Name = "Akku", Source = WidgetSource.System, System = new() { Metric = SystemMetric.Battery }, IntervalSeconds = 60,
                Look = new() { Icon = "battery", WarningAbove = 25, CriticalAbove = 10, LowIsBad = true },
                Click = Details(),
            }),
            new("uptime", "Laufzeit", "Wie lange der Computer schon läuft.", Computer, "clock", new WidgetInput
            {
                Name = "Laufzeit", Source = WidgetSource.System, System = new() { Metric = SystemMetric.Uptime }, IntervalSeconds = 300,
                Look = new() { Icon = "power", IconColor = WidgetColor.Muted },
                Click = Details(),
            }),
            new("world-clock", "Weltzeit", "Die Uhrzeit einer anderen Zeitzone – zum Beispiel der Kollegen in New York.", Computer, "globe", new WidgetInput
            {
                Name = "New York", Source = WidgetSource.Clock, Clock = new() { Format = "HH:mm", TimeZone = "America/New_York" }, IntervalSeconds = 15,
                Look = new() { Icon = "globe", Label = "NY", IconColor = WidgetColor.Blue },
                Click = Details(),
            }),
            new("ping", "Ping", "Die Antwortzeit eines Servers. Gelb ab 80 ms, rot ab 200 ms oder ohne Antwort.", Computer, "activity", new WidgetInput
            {
                Name = "Ping", Source = WidgetSource.Ping, Ping = new() { Host = "1.1.1.1" }, IntervalSeconds = 15,
                Look = new() { Icon = "activity", WarningAbove = 80, CriticalAbove = 200, ShowSparkline = true },
                Click = Details(),
            }),

            // ---- Home Assistant ---------------------------------------------------------------------------------------
            new("ha-lights", "Lichter an", "Wie viele Lichter in Home Assistant gerade an sind – mit „Alle aus“ im Fenster.", HomeAssistantCategory, "lightbulb", new WidgetInput
            {
                Name = "Home Assistant Lichter", Source = WidgetSource.HomeAssistant,
                HomeAssistant = new() { Mode = HomeAssistantMode.Count, Domain = "light", CountedState = "on" }, IntervalSeconds = 15,
                Look = new() { Icon = "home", Label = "HA:", Format = "{value} Lichter an", IconColor = WidgetColor.Accent, ValueColor = WidgetColor.Default },
                Click = Details(),
                QuickActions = [new() { Kind = ActionKind.HomeAssistantService, Label = "Alle aus", Icon = "power", Target = "light.turn_off", Argument = "all" }, Refresh()],
            }, ConnectionKind.HomeAssistant),
            new("ha-sensor", "Sensor", "Der Wert eines Sensors von Home Assistant (Temperatur, Luftfeuchte, CO₂ …).", HomeAssistantCategory, "thermometer", new WidgetInput
            {
                Name = "Wohnzimmer", Source = WidgetSource.HomeAssistant,
                HomeAssistant = new() { Mode = HomeAssistantMode.State, Entities = ["sensor.wohnzimmer_temperatur"] }, IntervalSeconds = 60,
                Look = new() { Icon = "thermometer", IconColor = WidgetColor.Teal },
                Click = Details(),
            }, ConnectionKind.HomeAssistant),
            new("ha-energy", "Energie", "Die Leistung mehrerer Steckdosen oder Zähler zusammen (W / kWh).", HomeAssistantCategory, "zap", new WidgetInput
            {
                Name = "Stromverbrauch", Source = WidgetSource.HomeAssistant,
                HomeAssistant = new() { Mode = HomeAssistantMode.Sum, Entities = ["sensor.steckdose_buero_leistung", "sensor.steckdose_tv_leistung"] }, IntervalSeconds = 15,
                Look = new() { Icon = "zap", IconColor = WidgetColor.Amber, WarningAbove = 1500, CriticalAbove = 3000, ShowSparkline = true },
                Click = Details(),
            }, ConnectionKind.HomeAssistant),
            new("ha-switch", "Schalter", "Ein Schalter von Home Assistant: zeigt an/aus, ein Klick schaltet um.", HomeAssistantCategory, "power", new WidgetInput
            {
                Name = "Kaffeemaschine", Source = WidgetSource.HomeAssistant,
                HomeAssistant = new() { Mode = HomeAssistantMode.State, Entities = ["switch.kaffeemaschine"] }, IntervalSeconds = 10,
                Look = new() { Icon = "power", Label = "Kaffee" },
                Click = new() { Kind = ActionKind.HomeAssistantService, Target = "switch.toggle", Argument = "switch.kaffeemaschine" },
                QuickActions = [new() { Kind = ActionKind.HomeAssistantService, Label = "Umschalten", Icon = "toggle", Target = "switch.toggle", Argument = "switch.kaffeemaschine" }],
            }, ConnectionKind.HomeAssistant),

            // ---- UniFi ------------------------------------------------------------------------------------------------
            new("unifi-wan", "WAN-Bandbreite", "Download und Upload deines Internetanschlusses von der UniFi-Konsole – mit Status, IP und Latenz im Fenster.", UniFiCategory, "wifi", new WidgetInput
            {
                Name = "UniFi WAN", Source = WidgetSource.UniFi, UniFi = new() { Metric = UniFiMetric.WanThroughput }, IntervalSeconds = 30,
                Look = new() { Icon = "wifi", IconColor = WidgetColor.Blue, ValueColor = WidgetColor.Green, SecondColor = WidgetColor.Blue, Compact = true },
                Click = Details(), QuickActions = [openUniFi, Refresh()],
            }, ConnectionKind.UniFi),
            new("unifi-clients", "Geräte im Netz", "Wie viele Geräte im WLAN und am Kabel sind.", UniFiCategory, "users", new WidgetInput
            {
                Name = "UniFi Geräte", Source = WidgetSource.UniFi, UniFi = new() { Metric = UniFiMetric.Clients }, IntervalSeconds = 60,
                Look = new() { Icon = "users", IconColor = WidgetColor.Blue },
                Click = Details(), QuickActions = [openUniFi],
            }, ConnectionKind.UniFi),
            new("unifi-status", "Internet-Status", "Ob das Internet läuft, mit der Latenz. Rot, wenn das WAN ausfällt.", UniFiCategory, "globe", new WidgetInput
            {
                Name = "Internet", Source = WidgetSource.UniFi, UniFi = new() { Metric = UniFiMetric.WanStatus }, IntervalSeconds = 30,
                Look = new() { Icon = "globe", ValueColor = WidgetColor.Green, WarningAbove = 60, CriticalAbove = 150 },
                Click = Details(), QuickActions = [openUniFi],
            }, ConnectionKind.UniFi),

            // ---- Web & APIs -------------------------------------------------------------------------------------------
            new("web-json", "REST-API (JSON)", "Ein Wert aus der JSON-Antwort einer beliebigen Adresse – Pfad wie data.temperature.", WebCategory, "globe", new WidgetInput
            {
                Name = "REST-Wert", Source = WidgetSource.Web, Web = new() { Url = "https://api.example.com/status", JsonPath = "data.value" }, IntervalSeconds = 60,
                Look = new() { Icon = "globe" },
                Click = Details(),
            }),
            new("weather", "Wetter", "Die Temperatur draußen von Open-Meteo (frei, ohne Schlüssel) – Koordinaten in der Adresse anpassen.", WebCategory, "sun", new WidgetInput
            {
                Name = "Wetter", Source = WidgetSource.Web,
                Web = new() { Url = "https://api.open-meteo.com/v1/forecast?latitude=52.52&longitude=13.41&current=temperature_2m,wind_speed_10m", JsonPath = "current.temperature_2m", SecondJsonPath = "current.wind_speed_10m" },
                IntervalSeconds = 900,
                Look = new() { Icon = "sun", IconColor = WidgetColor.Amber, Format = "{value} °C|{value2} km/h", SecondColor = WidgetColor.Muted, Decimals = 0 },
                Click = Details(),
            }),
            new("github-build", "GitHub-Build", "Das Ergebnis des letzten GitHub-Actions-Laufs eines Repositorys (öffentlich ohne Token).", WebCategory, "git", new WidgetInput
            {
                Name = "Build", Source = WidgetSource.Web,
                Web = new() { Url = "https://api.github.com/repos/Real-TTX/ThixBar/actions/runs?per_page=1", JsonPath = "workflow_runs[0].conclusion" }, IntervalSeconds = 300,
                Look = new() { Icon = "git", IconColor = WidgetColor.Violet, Label = "Build" },
                Click = new() { Kind = ActionKind.OpenUrl, Target = "https://github.com/Real-TTX/ThixBar/actions" },
            }),

            // ---- Scripts ----------------------------------------------------------------------------------------------
            new("ps-service", "Dienst-Status", "Ein PowerShell-Skript prüft einen Windows-Dienst und meldet sich grün oder rot – als Beispiel für eigene Skripte mit JSON-Ausgabe.", ScriptCategory, "terminal", new WidgetInput
            {
                Name = "Druckwarteschlange", Source = WidgetSource.Script, Platforms = WidgetPlatforms.Windows, IntervalSeconds = 60,
                Script = new()
                {
                    Shell = ScriptShell.PowerShell,
                    Code = """
                        # Ausgabe: eine Zeile Text – oder JSON mit text, value, status (ok|warning|critical), icon, color, tooltip, details
                        $service = Get-Service -Name 'Spooler' -ErrorAction SilentlyContinue
                        if ($null -eq $service) {
                            '{"text": "kein Dienst", "status": "warning"}'
                        } elseif ($service.Status -eq 'Running') {
                            @{ text = 'läuft'; status = 'ok'; details = @{ Dienst = $service.DisplayName; Start = "$($service.StartType)" } } | ConvertTo-Json -Compress
                        } else {
                            @{ text = 'gestoppt'; status = 'critical'; details = @{ Dienst = $service.DisplayName } } | ConvertTo-Json -Compress
                        }
                        """,
                },
                Look = new() { Icon = "terminal", IconColor = WidgetColor.Violet, Label = "Spooler" },
                Click = Details(),
                QuickActions = [new() { Kind = ActionKind.RunScript, Label = "Neu starten", Icon = "refresh", Shell = ScriptShell.PowerShell, Code = "Restart-Service -Name 'Spooler'; 'Neu gestartet'" }],
            }),
            new("ps-value", "PowerShell-Wert", "Ein eigenes PowerShell-Skript, dessen Ausgabe (Zahl oder Text) das Widget zeigt.", ScriptCategory, "terminal", new WidgetInput
            {
                Name = "Prozesse", Source = WidgetSource.Script, Platforms = WidgetPlatforms.Windows, IntervalSeconds = 30,
                Script = new() { Shell = ScriptShell.PowerShell, Code = "(Get-Process).Count" },
                Look = new() { Icon = "terminal", IconColor = WidgetColor.Violet, Format = "{value} Prozesse" },
                Click = Details(),
            }),
            new("shell-value", "Shell-Skript (Mac)", "Ein zsh-Skript auf dem Mac – hier der freie Platz der Startfestplatte.", ScriptCategory, "terminal", new WidgetInput
            {
                Name = "Frei auf dem Mac", Source = WidgetSource.Script, Platforms = WidgetPlatforms.MacOS, IntervalSeconds = 300,
                Script = new() { Shell = ScriptShell.Shell, Code = "df -h / | awk 'NR==2 {print $4}'" },
                Look = new() { Icon = "hard-drive", IconColor = WidgetColor.Violet, Label = "frei" },
                Click = Details(),
            }),
        ];
    }
}
