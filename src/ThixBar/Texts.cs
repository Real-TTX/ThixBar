using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar;

/// <summary>The words of the model values (sources, metrics, colours, actions, states), German and English.</summary>
internal static class Texts
{
    /// <summary>"vor 3 Min." / "Heute, 14:28" …</summary>
    public static string Ago(DateTimeOffset value)
    {
        var span = AppClock.UtcNow - value.ToUniversalTime();
        return span.TotalSeconds < 10 ? T("gerade eben", "just now")
            : span.TotalMinutes < 1 ? F("vor {0} s", "{0} s ago", (int)span.TotalSeconds)
            : span.TotalMinutes < 60 ? F("vor {0} Min.", "{0} min ago", (int)span.TotalMinutes)
            : Ui.FormatTime(value);
    }

    /// <summary>"1 Widget", "3 Widgets".</summary>
    public static string Count(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{Ui.FormatCount(count)} {many}";

    /// <summary>"1 Widget" / "1 widget", "3 Widgets" / "3 widgets": the words as German and English pairs.</summary>
    public static string Count(int count, string oneDe, string oneEn, string manyDe, string manyEn) => Count(count, T(oneDe, oneEn), T(manyDe, manyEn));

    public static string SourceName(WidgetSource source) => source switch
    {
        WidgetSource.System => T("Dieser Computer", "This computer"),
        WidgetSource.HomeAssistant => "Home Assistant",
        WidgetSource.UniFi => "UniFi",
        WidgetSource.Web => T("Web / REST-API", "Web / REST API"),
        WidgetSource.Script => T("Skript", "Script"),
        WidgetSource.Ping => "Ping",
        WidgetSource.FritzBox => "FRITZ!Box",
        _ => T("Uhr", "Clock"),
    };

    public static string SourceIcon(WidgetSource source) => source switch
    {
        WidgetSource.System => "monitor",
        WidgetSource.HomeAssistant => "home",
        WidgetSource.UniFi => "wifi",
        WidgetSource.Web => "globe",
        WidgetSource.Script => "terminal",
        WidgetSource.Ping => "activity",
        WidgetSource.FritzBox => "router",
        _ => "clock",
    };

    public static string MetricName(SystemMetric metric) => metric switch
    {
        SystemMetric.CpuLoad => T("Prozessorlast", "Processor load"),
        SystemMetric.CpuTemperature => T("Prozessortemperatur", "Processor temperature"),
        SystemMetric.Memory => T("Arbeitsspeicher", "Memory"),
        SystemMetric.Network => T("Netzwerk – Download", "Network – download"),
        SystemMetric.NetworkUp => T("Netzwerk – Upload", "Network – upload"),
        SystemMetric.Disk => T("Laufwerk – belegt (%)", "Drive – used (%)"),
        SystemMetric.DiskFree => T("Laufwerk – frei (GB)", "Drive – free (GB)"),
        SystemMetric.Battery => T("Akku", "Battery"),
        _ => T("Laufzeit seit dem Start", "Uptime"),
    };

    public static string HomeAssistantModeName(HomeAssistantMode mode) => mode switch
    {
        HomeAssistantMode.State => T("Zustand einer Entität", "State of an entity"),
        HomeAssistantMode.Count => T("Anzahl in einem Bereich (z. B. Lichter an)", "Count in a domain (e.g. lights on)"),
        HomeAssistantMode.Area => T("Raum (Temperatur, Lichter, alles darin)", "Room (temperature, lights, everything in it)"),
        HomeAssistantMode.Energy => T("Energie-Dashboard (Netz, Solar, Akku, Haus – ohne Einrichtung)", "Energy dashboard (grid, solar, battery, home – no setup)"),
        _ => T("Summe mehrerer Entitäten (z. B. Leistung)", "Sum of several entities (e.g. power)"),
    };

    /// <summary>The filter chips of the entity picker.</summary>
    public static string EntityTypeName(EntityType type) => type switch
    {
        EntityType.Light => T("Lichter", "Lights"),
        EntityType.Switch => T("Schalter", "Switches"),
        EntityType.Sensor => T("Sensoren", "Sensors"),
        EntityType.Climate => T("Klima", "Climate"),
        EntityType.Cover => T("Abdeckungen", "Covers"),
        EntityType.Media => T("Medien", "Media"),
        EntityType.Person => T("Personen", "People"),
        _ => T("Sonstige", "Other"),
    };

    public static string EntityTypeIcon(EntityType type) => type switch
    {
        EntityType.Light => "lightbulb",
        EntityType.Switch => "power",
        EntityType.Sensor => "activity",
        EntityType.Climate => "thermometer",
        EntityType.Cover => "layers",
        EntityType.Media => "play",
        EntityType.Person => "user",
        _ => "more-horizontal",
    };

    /// <summary>A domain of Home Assistant in words, many of them ("light" → "Lichter"); an unknown one stays as it is.</summary>
    public static string DomainName(string domain) => domain switch
    {
        "light" => T("Lichter", "Lights"),
        "switch" => T("Schalter", "Switches"),
        "sensor" => T("Sensoren", "Sensors"),
        "binary_sensor" => T("Binärsensoren", "Binary sensors"),
        "climate" => T("Thermostate", "Thermostats"),
        "cover" => T("Abdeckungen", "Covers"),
        "media_player" => T("Mediaplayer", "Media players"),
        "person" => T("Personen", "People"),
        "device_tracker" => T("Geräte-Tracker", "Device trackers"),
        "fan" => T("Ventilatoren", "Fans"),
        "lock" => T("Schlösser", "Locks"),
        "scene" => T("Szenen", "Scenes"),
        "script" => T("Skripte", "Scripts"),
        "automation" => T("Automationen", "Automations"),
        "input_boolean" => T("Schalter (Helfer)", "Switches (helpers)"),
        "input_number" => T("Zahlen (Helfer)", "Numbers (helpers)"),
        "input_select" => T("Auswahlen (Helfer)", "Selects (helpers)"),
        "button" or "input_button" => T("Tasten", "Buttons"),
        "update" => "Updates",
        "weather" => T("Wetter", "Weather"),
        "vacuum" => T("Staubsauger", "Vacuums"),
        "camera" => T("Kameras", "Cameras"),
        "zone" => T("Zonen", "Zones"),
        "sun" => T("Sonne", "Sun"),
        _ => domain,
    };

    /// <summary>"Lichter (light) – 14" (a count below zero: not known yet).</summary>
    public static string DomainLine(DomainChoice choice)
    {
        var name = DomainName(choice.Domain);
        var head = name == choice.Domain ? name : $"{name} ({choice.Domain})";
        return choice.Count >= 0 ? $"{head} – {choice.Count}" : head;
    }

    public static string UniFiMetricName(UniFiMetric metric) => metric switch
    {
        UniFiMetric.WanThroughput => T("WAN – Download", "WAN – download"),
        UniFiMetric.WanUpload => T("WAN – Upload", "WAN – upload"),
        UniFiMetric.Clients => T("Geräte im Netz", "Devices on the network"),
        _ => T("Internet-Status und Latenz", "Internet status and latency"),
    };

    public static string FritzBoxMetricName(FritzBoxMetric metric) => metric switch
    {
        FritzBoxMetric.Throughput => T("Internet-Geschwindigkeit (Download und Upload)", "Internet speed (download and upload)"),
        FritzBoxMetric.Download => "Download",
        FritzBoxMetric.Upload => "Upload",
        FritzBoxMetric.Line => T("Leitung (Download und Upload der Synchronisation)", "Line (download and upload of the sync)"),
        FritzBoxMetric.InternetStatus => T("Internet-Status (online, seit wann, IP)", "Internet status (online, since when, IP)"),
        FritzBoxMetric.Devices => T("Geräte online", "Devices online"),
        _ => T("Gästenetz (an / aus, schaltbar)", "Guest network (on / off, switchable)"),
    };

    /// <summary>What a guest network action does: umschalten, ein, aus.</summary>
    public static IReadOnlyList<(string Target, string Name)> GuestTargets =>
        [("toggle", T("Umschalten (an ↔ aus)", "Toggle (on ↔ off)")), ("on", T("Einschalten", "Turn on")), ("off", T("Ausschalten", "Turn off"))];

    public static string ShellName(ScriptShell shell) => shell switch
    {
        ScriptShell.PowerShell => OperatingSystem.IsWindows() ? "PowerShell (Windows PowerShell 5.1)" : "PowerShell",
        ScriptShell.Pwsh => "PowerShell 7 (pwsh)",
        _ => OperatingSystem.IsWindows() ? T("Eingabeaufforderung (cmd)", "Command Prompt (cmd)") : OperatingSystem.IsMacOS() ? "Shell (zsh)" : "Shell (bash)",
    };

    public static string PlatformName(WidgetPlatforms platforms) => platforms switch
    {
        WidgetPlatforms.Windows => T("Nur Windows", "Windows only"),
        WidgetPlatforms.MacOS => T("Nur macOS", "macOS only"),
        _ => T("Windows, macOS und Linux", "Windows, macOS and Linux"),
    };

    public static string ActionName(ActionKind kind) => kind switch
    {
        ActionKind.None => T("Nichts", "Nothing"),
        ActionKind.ShowDetails => T("Details anzeigen (Fenster)", "Show details (window)"),
        ActionKind.OpenUrl => T("Web-Adresse öffnen", "Open web address"),
        ActionKind.RunScript => T("Skript ausführen", "Run script"),
        ActionKind.HomeAssistantService => T("Home-Assistant-Dienst aufrufen", "Call Home Assistant service"),
        ActionKind.Refresh => T("Jetzt aktualisieren", "Refresh now"),
        ActionKind.ToggleEntity => T("Home Assistant schalten (an / aus)", "Switch Home Assistant (on / off)"),
        ActionKind.HomeAssistantDashboard => T("Home-Assistant-Dashboard öffnen", "Open Home Assistant dashboard"),
        ActionKind.FritzBoxGuestNetwork => T("FRITZ!Box-Gästenetz schalten", "Switch FRITZ!Box guest network"),
        _ => T("Programm oder Datei öffnen", "Open program or file"),
    };

    public static string ColorName(WidgetColor color) => color.Key switch
    {
        "Default" => T("Automatisch", "Automatic"),
        "Accent" => T("Akzent", "Accent"),
        "Green" => T("Grün", "Green"),
        "Blue" => T("Blau", "Blue"),
        "Amber" => T("Gelb", "Yellow"),
        "Red" => T("Rot", "Red"),
        "Violet" => T("Violett", "Violet"),
        "Teal" => T("Türkis", "Teal"),
        "Pink" => "Pink",
        "Muted" => T("Grau", "Gray"),
        "None" => T("Keine", "None"),
        _ => color.Key,
    };

    public static string VisualName(WidgetVisual visual) => visual switch
    {
        WidgetVisual.Text => "Text",
        WidgetVisual.Stacked => T("Übereinander", "Stacked"),
        WidgetVisual.Graph => T("Kurve", "Graph"),
        WidgetVisual.Bars => T("Balken", "Bars"),
        WidgetVisual.Gauge => T("Ring", "Gauge"),
        WidgetVisual.Flow => T("Energiefluss", "Energy flow"),
        _ => T("Schalter", "Switch"),
    };

    public static string VisualIcon(WidgetVisual visual) => visual switch
    {
        WidgetVisual.Text => "type",
        WidgetVisual.Stacked => "list",
        WidgetVisual.Graph => "activity",
        WidgetVisual.Bars => "bar-chart",
        WidgetVisual.Gauge => "circle",
        WidgetVisual.Flow => "zap",
        _ => "toggle",
    };

    public static string GraphStyleName(GraphStyle style) => style switch
    {
        GraphStyle.Area => T("Linie mit Fläche", "Line with area"),
        GraphStyle.Line => T("Nur Linie", "Line only"),
        _ => T("Säulen", "Columns"),
    };

    public static string TextPlacementName(TextPlacement placement) => placement switch
    {
        TextPlacement.Beside => T("Daneben", "Beside"),
        TextPlacement.Inside => T("Darauf / darin", "On it / inside"),
        _ => T("Ohne Text", "No text"),
    };

    public static string ConnectionKindName(ConnectionKind kind) => kind switch
    {
        ConnectionKind.HomeAssistant => "Home Assistant",
        ConnectionKind.UniFi => T("UniFi-Konsole", "UniFi console"),
        ConnectionKind.FritzBox => "FRITZ!Box",
        _ => T("Web-Dienst", "Web service"),
    };

    public static string ConnectionIcon(ConnectionKind kind) => kind switch
    {
        ConnectionKind.HomeAssistant => "home",
        ConnectionKind.UniFi => "wifi",
        ConnectionKind.FritzBox => "router",
        _ => "globe",
    };

    public static string PlacementName(BarPlacement placement) => placement switch
    {
        BarPlacement.TaskbarRight => T("Taskleiste rechts", "Task bar, right"),
        BarPlacement.TaskbarLeft => T("Taskleiste links", "Task bar, left"),
        BarPlacement.FloatingBottomRight => T("Schwebend unten rechts", "Floating, bottom right"),
        _ => T("Schwebend oben", "Floating, top"),
    };

    public static string StyleName(WidgetStyle style) => style == WidgetStyle.Chip
        ? T("Kacheln mit Hintergrund", "Tiles with a background")
        : T("Schlicht wie die Symbole des Systems", "Plain like the system’s icons");

    /// <summary>The state of a widget in words: "OK", "Warnung", "Kritisch", "Fehler", "Pausiert".</summary>
    public static string StatusName(WidgetStatus status) => status switch
    {
        WidgetStatus.Ok => "OK",
        WidgetStatus.Warning => T("Warnung", "Warning"),
        WidgetStatus.Critical => T("Kritisch", "Critical"),
        WidgetStatus.Error => T("Keine Antwort", "No answer"),
        WidgetStatus.Paused => T("Pausiert", "Paused"),
        _ => T("Wartet", "Waiting"),
    };

    /// <summary>The theme token of a status (the dot of a row).</summary>
    public static string StatusToken(WidgetStatus status) => status switch
    {
        WidgetStatus.Ok => "Mat.Success",
        WidgetStatus.Warning => "Mat.Warning",
        WidgetStatus.Critical or WidgetStatus.Error => "Mat.Danger",
        _ => "Mat.TextFaint",
    };

    /// <summary>"Home Assistant · Zuhause · Lichter an", the second line of a widget ("+ 2 Werte" when it has more).</summary>
    public static string SourceLine(Widget widget)
    {
        if (widget.Values.Count == 0)
        {
            return T("Keine Werte", "No values");
        }

        var line = ValueLine(widget.Values[0]);
        var sources = widget.Values.Select(value => (value.Source, value.ConnectionId)).Distinct().Count();
        return widget.Values.Count == 1 ? line
            : sources == 1 ? F("{0} · {1} Werte", "{0} · {1} values", line, widget.Values.Count)
            : widget.Values.Count == 2 ? F("{0} · + 1 Wert", "{0} · + 1 value", line)
            : F("{0} · + {1} Werte", "{0} · + {1} values", line, widget.Values.Count - 1);
    }

    /// <summary>"Home Assistant · Zuhause · light.kueche", the source of one value.</summary>
    public static string ValueLine(WidgetValue value)
    {
        var connection = value.ConnectionId != Guid.Empty ? ConnectionService.Get(value.ConnectionId)?.Name : null;
        var what = value.Source switch
        {
            WidgetSource.System => value.System.Metric is SystemMetric.Disk or SystemMetric.DiskFree && value.System.Target == "*"
                ? $"{MetricName(value.System.Metric)} · {T("alle Laufwerke", "every drive")}"
                : MetricName(value.System.Metric),
            WidgetSource.HomeAssistant => value.HomeAssistant.Mode switch
            {
                HomeAssistantMode.Count => $"{value.HomeAssistant.Domain} = {value.HomeAssistant.CountedState}",
                HomeAssistantMode.Area => F("Raum {0}", "Room {0}", value.HomeAssistant.Area),
                HomeAssistantMode.Energy => T("Energie-Dashboard", "Energy dashboard"),
                _ => string.Join(", ", value.HomeAssistant.Entities.Take(2)),
            },
            WidgetSource.UniFi => UniFiMetricName(value.UniFi.Metric),
            WidgetSource.FritzBox => FritzBoxMetricName(value.FritzBox.Metric),
            WidgetSource.Web => value.Web.JsonPath.Length > 0 ? value.Web.JsonPath : value.Web.Url,
            WidgetSource.Script => ShellName(value.Script.Shell),
            WidgetSource.Ping => value.Ping.Host,
            _ => value.Clock.TimeZone.Length > 0 ? value.Clock.TimeZone : T("Ortszeit", "Local time"),
        };
        return string.Join(" · ", new[] { SourceName(value.Source), connection, what }.Where(part => !string.IsNullOrEmpty(part)));
    }

    /// <summary>"alle 30 s", "jede Minute", "alle 5 Min.".</summary>
    public static string Interval(int seconds) => seconds switch
    {
        < 60 => F("alle {0} s", "every {0} s", seconds),
        60 => T("jede Minute", "every minute"),
        < 3600 when seconds % 60 == 0 => F("alle {0} Min.", "every {0} min", seconds / 60),
        3600 => T("jede Stunde", "every hour"),
        _ when seconds % 3600 == 0 => F("alle {0} Std.", "every {0} h", seconds / 3600),
        _ => F("alle {0} s", "every {0} s", seconds),
    };

    public static string CloudState(SyncState state) => !SyncService.IsConnected ? T("Nur hier (keine Cloud)", "Only here (no cloud)") : state switch
    {
        SyncState.Synced => T("In der Cloud", "In the cloud"),
        SyncState.Pending => T("Wartet auf die Cloud", "Waiting for the cloud"),
        _ => T("Nur auf diesem Gerät", "Only on this device"),
    };
}
