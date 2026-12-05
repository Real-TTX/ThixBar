using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar;

/// <summary>The German words of the model values (sources, metrics, colours, actions, states).</summary>
internal static class Texts
{
    /// <summary>"vor 3 Min." / "Heute, 14:28" …</summary>
    public static string Ago(DateTimeOffset value)
    {
        var span = AppClock.UtcNow - value.ToUniversalTime();
        return span.TotalSeconds < 10 ? "gerade eben"
            : span.TotalMinutes < 1 ? $"vor {(int)span.TotalSeconds} s"
            : span.TotalMinutes < 60 ? $"vor {(int)span.TotalMinutes} Min."
            : Ui.FormatTime(value);
    }

    /// <summary>"1 Widget", "3 Widgets".</summary>
    public static string Count(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{Ui.FormatCount(count)} {many}";

    public static string SourceName(WidgetSource source) => source switch
    {
        WidgetSource.System => "Dieser Computer",
        WidgetSource.HomeAssistant => "Home Assistant",
        WidgetSource.UniFi => "UniFi",
        WidgetSource.Web => "Web / REST-API",
        WidgetSource.Script => "Skript",
        WidgetSource.Ping => "Ping",
        WidgetSource.FritzBox => "FRITZ!Box",
        _ => "Uhr",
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
        SystemMetric.CpuLoad => "Prozessorlast",
        SystemMetric.CpuTemperature => "Prozessortemperatur",
        SystemMetric.Memory => "Arbeitsspeicher",
        SystemMetric.Network => "Netzwerk – Download",
        SystemMetric.NetworkUp => "Netzwerk – Upload",
        SystemMetric.Disk => "Laufwerk – belegt (%)",
        SystemMetric.DiskFree => "Laufwerk – frei (GB)",
        SystemMetric.Battery => "Akku",
        _ => "Laufzeit seit dem Start",
    };

    public static string HomeAssistantModeName(HomeAssistantMode mode) => mode switch
    {
        HomeAssistantMode.State => "Zustand einer Entität",
        HomeAssistantMode.Count => "Anzahl in einem Bereich (z. B. Lichter an)",
        HomeAssistantMode.Area => "Raum (Temperatur, Lichter, alles darin)",
        HomeAssistantMode.Energy => "Energie-Dashboard (Netz, Solar, Akku, Haus – ohne Einrichtung)",
        _ => "Summe mehrerer Entitäten (z. B. Leistung)",
    };

    /// <summary>The filter chips of the entity picker.</summary>
    public static string EntityTypeName(EntityType type) => type switch
    {
        EntityType.Light => "Lichter",
        EntityType.Switch => "Schalter",
        EntityType.Sensor => "Sensoren",
        EntityType.Climate => "Klima",
        EntityType.Cover => "Abdeckungen",
        EntityType.Media => "Medien",
        EntityType.Person => "Personen",
        _ => "Sonstige",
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
        "light" => "Lichter",
        "switch" => "Schalter",
        "sensor" => "Sensoren",
        "binary_sensor" => "Binärsensoren",
        "climate" => "Thermostate",
        "cover" => "Abdeckungen",
        "media_player" => "Mediaplayer",
        "person" => "Personen",
        "device_tracker" => "Geräte-Tracker",
        "fan" => "Ventilatoren",
        "lock" => "Schlösser",
        "scene" => "Szenen",
        "script" => "Skripte",
        "automation" => "Automationen",
        "input_boolean" => "Schalter (Helfer)",
        "input_number" => "Zahlen (Helfer)",
        "input_select" => "Auswahlen (Helfer)",
        "button" or "input_button" => "Tasten",
        "update" => "Updates",
        "weather" => "Wetter",
        "vacuum" => "Staubsauger",
        "camera" => "Kameras",
        "zone" => "Zonen",
        "sun" => "Sonne",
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
        UniFiMetric.WanThroughput => "WAN – Download",
        UniFiMetric.WanUpload => "WAN – Upload",
        UniFiMetric.Clients => "Geräte im Netz",
        _ => "Internet-Status und Latenz",
    };

    public static string FritzBoxMetricName(FritzBoxMetric metric) => metric switch
    {
        FritzBoxMetric.Throughput => "Internet-Geschwindigkeit (Download und Upload)",
        FritzBoxMetric.Download => "Download",
        FritzBoxMetric.Upload => "Upload",
        FritzBoxMetric.Line => "Leitung (Download und Upload der Synchronisation)",
        FritzBoxMetric.InternetStatus => "Internet-Status (online, seit wann, IP)",
        FritzBoxMetric.Devices => "Geräte online",
        _ => "Gästenetz (an / aus, schaltbar)",
    };

    /// <summary>What a guest network action does: umschalten, ein, aus.</summary>
    public static readonly IReadOnlyList<(string Target, string Name)> GuestTargets = [("toggle", "Umschalten (an ↔ aus)"), ("on", "Einschalten"), ("off", "Ausschalten")];

    public static string ShellName(ScriptShell shell) => shell switch
    {
        ScriptShell.PowerShell => OperatingSystem.IsWindows() ? "PowerShell (Windows PowerShell 5.1)" : "PowerShell",
        ScriptShell.Pwsh => "PowerShell 7 (pwsh)",
        _ => OperatingSystem.IsWindows() ? "Eingabeaufforderung (cmd)" : "Shell (zsh)",
    };

    public static string PlatformName(WidgetPlatforms platforms) => platforms switch
    {
        WidgetPlatforms.Windows => "Nur Windows",
        WidgetPlatforms.MacOS => "Nur macOS",
        _ => "Windows und macOS",
    };

    public static string ActionName(ActionKind kind) => kind switch
    {
        ActionKind.None => "Nichts",
        ActionKind.ShowDetails => "Details anzeigen (Fenster)",
        ActionKind.OpenUrl => "Web-Adresse öffnen",
        ActionKind.RunScript => "Skript ausführen",
        ActionKind.HomeAssistantService => "Home-Assistant-Dienst aufrufen",
        ActionKind.Refresh => "Jetzt aktualisieren",
        ActionKind.ToggleEntity => "Home Assistant schalten (an / aus)",
        ActionKind.HomeAssistantDashboard => "Home-Assistant-Dashboard öffnen",
        ActionKind.FritzBoxGuestNetwork => "FRITZ!Box-Gästenetz schalten",
        _ => "Programm oder Datei öffnen",
    };

    public static string ColorName(WidgetColor color) => color.Key switch
    {
        "Default" => "Automatisch",
        "Accent" => "Akzent",
        "Green" => "Grün",
        "Blue" => "Blau",
        "Amber" => "Gelb",
        "Red" => "Rot",
        "Violet" => "Violett",
        "Teal" => "Türkis",
        "Pink" => "Pink",
        "Muted" => "Grau",
        "None" => "Keine",
        _ => color.Key,
    };

    public static string VisualName(WidgetVisual visual) => visual switch
    {
        WidgetVisual.Text => "Text",
        WidgetVisual.Stacked => "Übereinander",
        WidgetVisual.Graph => "Kurve",
        WidgetVisual.Bars => "Balken",
        WidgetVisual.Gauge => "Ring",
        WidgetVisual.Flow => "Energiefluss",
        _ => "Schalter",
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
        GraphStyle.Area => "Linie mit Fläche",
        GraphStyle.Line => "Nur Linie",
        _ => "Säulen",
    };

    public static string TextPlacementName(TextPlacement placement) => placement switch
    {
        TextPlacement.Beside => "Daneben",
        TextPlacement.Inside => "Darauf / darin",
        _ => "Ohne Text",
    };

    public static string ConnectionKindName(ConnectionKind kind) => kind switch
    {
        ConnectionKind.HomeAssistant => "Home Assistant",
        ConnectionKind.UniFi => "UniFi-Konsole",
        ConnectionKind.FritzBox => "FRITZ!Box",
        _ => "Web-Dienst",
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
        BarPlacement.TaskbarRight => "Taskleiste rechts",
        BarPlacement.TaskbarLeft => "Taskleiste links",
        BarPlacement.FloatingBottomRight => "Schwebend unten rechts",
        _ => "Schwebend oben",
    };

    public static string StyleName(WidgetStyle style) => style == WidgetStyle.Chip ? "Kacheln mit Hintergrund" : "Schlicht wie die Symbole des Systems";

    /// <summary>The state of a widget in words: "OK", "Warnung", "Kritisch", "Fehler", "Pausiert".</summary>
    public static string StatusName(WidgetStatus status) => status switch
    {
        WidgetStatus.Ok => "OK",
        WidgetStatus.Warning => "Warnung",
        WidgetStatus.Critical => "Kritisch",
        WidgetStatus.Error => "Keine Antwort",
        WidgetStatus.Paused => "Pausiert",
        _ => "Wartet",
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
            return "Keine Werte";
        }

        var line = ValueLine(widget.Values[0]);
        var sources = widget.Values.Select(value => (value.Source, value.ConnectionId)).Distinct().Count();
        return widget.Values.Count == 1 ? line
            : sources == 1 ? $"{line} · {widget.Values.Count} Werte"
            : $"{line} · + {widget.Values.Count - 1} {(widget.Values.Count == 2 ? "Wert" : "Werte")}";
    }

    /// <summary>"Home Assistant · Zuhause · light.kueche", the source of one value.</summary>
    public static string ValueLine(WidgetValue value)
    {
        var connection = value.ConnectionId != Guid.Empty ? ConnectionService.Get(value.ConnectionId)?.Name : null;
        var what = value.Source switch
        {
            WidgetSource.System => value.System.Metric is SystemMetric.Disk or SystemMetric.DiskFree && value.System.Target == "*"
                ? $"{MetricName(value.System.Metric)} · alle Laufwerke"
                : MetricName(value.System.Metric),
            WidgetSource.HomeAssistant => value.HomeAssistant.Mode switch
            {
                HomeAssistantMode.Count => $"{value.HomeAssistant.Domain} = {value.HomeAssistant.CountedState}",
                HomeAssistantMode.Area => $"Raum {value.HomeAssistant.Area}",
                HomeAssistantMode.Energy => "Energie-Dashboard",
                _ => string.Join(", ", value.HomeAssistant.Entities.Take(2)),
            },
            WidgetSource.UniFi => UniFiMetricName(value.UniFi.Metric),
            WidgetSource.FritzBox => FritzBoxMetricName(value.FritzBox.Metric),
            WidgetSource.Web => value.Web.JsonPath.Length > 0 ? value.Web.JsonPath : value.Web.Url,
            WidgetSource.Script => ShellName(value.Script.Shell),
            WidgetSource.Ping => value.Ping.Host,
            _ => value.Clock.TimeZone.Length > 0 ? value.Clock.TimeZone : "Ortszeit",
        };
        return string.Join(" · ", new[] { SourceName(value.Source), connection, what }.Where(part => !string.IsNullOrEmpty(part)));
    }

    /// <summary>"alle 30 s", "jede Minute", "alle 5 Min.".</summary>
    public static string Interval(int seconds) => seconds switch
    {
        < 60 => $"alle {seconds} s",
        60 => "jede Minute",
        < 3600 when seconds % 60 == 0 => $"alle {seconds / 60} Min.",
        3600 => "jede Stunde",
        _ when seconds % 3600 == 0 => $"alle {seconds / 3600} Std.",
        _ => $"alle {seconds} s",
    };

    public static string CloudState(SyncState state) => !SyncService.IsConnected ? "Nur hier (keine Cloud)" : state switch
    {
        SyncState.Synced => "In der Cloud",
        SyncState.Pending => "Wartet auf die Cloud",
        _ => "Nur auf diesem Gerät",
    };
}
