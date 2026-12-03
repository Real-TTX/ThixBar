using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// Sample data for the snapshots, the self test and the tests: two data sources (Home Assistant "Zuhause", UniFi "UDM Pro"), the widgets of the
/// pictures (CPU temperature, RAM, UniFi WAN, a PowerShell status, Home Assistant lights and energy, a clock) and their readings with a curve –
/// without asking any source. Everything lives in the data folder of the run (never the person's).
/// </summary>
public static class SampleData
{
    public const string HomeAssistantName = "Zuhause";
    public const string UniFiName = "UDM Pro";

    /// <summary>Creates the data sources and widgets (once per data folder) and gives the engine their readings.</summary>
    public static void Create()
    {
        if (WidgetService.List().Count == 0)
        {
            CreateWidgets();
        }

        UseReadings();
    }

    /// <summary>The readings of the sample widgets (with a curve of 40 points), as if every source had answered.</summary>
    public static void UseReadings()
    {
        var widgets = WidgetService.Shown();
        var readings = new List<WidgetReading>();
        var histories = new Dictionary<Guid, IReadOnlyList<HistoryPoint>>();
        foreach (var widget in widgets)
        {
            var (value, history) = SampleValue(widget);
            readings.Add(value.Status == WidgetStatus.Paused ? WidgetFormat.Paused(widget, AppClock.UtcNow) : WidgetFormat.Compose(widget, value, AppClock.UtcNow));
            if (history.Count > 0)
            {
                histories[widget.Id] = history;
            }
        }

        WidgetEngine.UseReadings(widgets, readings, histories);
    }

    /// <summary>What the source of a sample widget "answers", with a curve.</summary>
    public static (SourceValue Value, IReadOnlyList<HistoryPoint> History) SampleValue(Widget widget)
    {
        var name = widget.TemplateId;
        return name switch
        {
            "cpu-temperature" => (new SourceValue { Value = 52, Unit = "°C", DefaultFormat = "{value}{unit}", Details = [new("Temperatur", "52,0 °C"), new("Höchstwert heute", "71,0 °C")] }, Curve(48, 8, 0)),
            "memory" => (new SourceValue { Value = 68, Unit = "%", DefaultFormat = "{value} {unit}", Details = [new("Belegt", "21,8 GB"), new("Frei", "10,2 GB"), new("Gesamt", "32,0 GB")] }, Curve(66, 4, 1)),
            "unifi-wan" => (new SourceValue
            {
                Value = 124.6, Value2 = 23.8, Unit = "Mbit/s", DefaultDecimals = 1, DefaultFormat = "↓ {value} {unit}|↑ {value2} {unit}",
                Details = [new("Download", "124,6 Mbit/s"), new("Upload", "23,8 Mbit/s"), new("WAN", "verbunden"), new("IP", "203.0.113.42"), new("Latenz", "8 ms"), new("Uptime", "12 T 4 h")],
            }, Curve(95, 45, 2, second: true)),
            "ps-service" => (new SourceValue { Text = "Build OK", Status = WidgetStatus.Ok, DefaultFormat = "{text}", Details = [new("Pipeline", "ThixBar · main"), new("Dauer", "4 min 12 s")] }, []),
            "ha-lights" => (new SourceValue { Value = 8, DefaultFormat = "{value} von 23", Details = [new("Küche", "on"), new("Wohnzimmer", "on"), new("Flur", "on")] }, Curve(6, 3, 3)),
            "ha-energy" => (new SourceValue { Value = 1.42, Unit = "kW", DefaultDecimals = 2, DefaultFormat = "{value} {unit}", Details = [new("Büro", "0,38 kW"), new("Wohnzimmer", "1,04 kW")] }, Curve(1.2, 0.6, 4)),
            "world-clock" => (new SourceValue { Text = "04:24", DefaultFormat = "{text}", Details = [new("Zeitzone", "(UTC-05:00) Eastern Time"), new("Datum", "Montag, 30. November 2026")] }, []),
            _ => (new SourceValue { Value = 23, Unit = "%", DefaultFormat = "{value} {unit}" }, Curve(20, 10, 5)),
        };
    }

    private static void CreateWidgets()
    {
        var home = ConnectionService.Create(new ConnectionInput
        {
            Name = HomeAssistantName, Kind = ConnectionKind.HomeAssistant, Url = "http://homeassistant.local:8123", Secret = "sample-token",
        });
        var unifi = ConnectionService.Create(new ConnectionInput
        {
            Name = UniFiName, Kind = ConnectionKind.UniFi, Url = "https://192.168.1.1", UserName = "thixbar", Secret = "sample-password", AllowInvalidCertificate = true,
        });
        ConnectionService.Create(new ConnectionInput { Name = "Status-API", Kind = ConnectionKind.Web, Url = "https://status.example.com" });

        WidgetInput FromTemplate(string id) => TemplateService.InputFor(TemplateService.Find(id)!);
        WidgetService.Create(FromTemplate("cpu-temperature") with { Name = "CPU-Temperatur", Description = "System · CPU-Temperatur", Platforms = WidgetPlatforms.All });
        WidgetService.Create(FromTemplate("memory") with { Name = "Arbeitsspeicher", Description = "System · Speicherauslastung" });
        WidgetService.Create(FromTemplate("unifi-wan") with
        {
            Name = "UniFi WAN-Bandbreite", Description = "UniFi API · WAN-Durchsatz (↓ / ↑)",
            UniFi = new() { ConnectionId = unifi.Id, Metric = UniFiMetric.WanThroughput },
            QuickActions = [new() { Kind = ActionKind.OpenUrl, Label = "UniFi öffnen", Icon = "external", Target = unifi.Url }, new() { Kind = ActionKind.Refresh, Label = "Aktualisieren", Icon = "refresh" }],
        });
        WidgetService.Create(FromTemplate("ps-service") with
        {
            Name = "Build-Status", Description = "PowerShell · eigenes Skript (Status)", Platforms = WidgetPlatforms.All,
            Look = new() { Icon = "terminal", IconColor = WidgetColor.Violet, ValueColor = WidgetColor.Green },
        });
        WidgetService.Create(FromTemplate("ha-lights") with
        {
            Name = "Home Assistant Lichter", Description = "Home Assistant · Lichter und Steuerung",
            HomeAssistant = new() { ConnectionId = home.Id, Mode = HomeAssistantMode.Count, Domain = "light", CountedState = "on" },
            Look = new() { Icon = "home", Format = "{value} Lichter an", IconColor = WidgetColor.Accent, ValueColor = WidgetColor.Default },
        });
        WidgetService.Create(FromTemplate("ha-energy") with
        {
            Name = "Home Assistant Energie", Description = "Home Assistant · Leistung (kW)",
            HomeAssistant = new() { ConnectionId = home.Id, Mode = HomeAssistantMode.Sum, Entities = ["sensor.buero_leistung", "sensor.wohnzimmer_leistung"] },
            Look = new() { Icon = "zap", IconColor = WidgetColor.Amber, WarningAbove = 2.5, CriticalAbove = 3.5 },
        });
        var clock = WidgetService.Create(FromTemplate("world-clock") with { Description = "Uhr · Zeitzone New York" });
        WidgetService.SetEnabled(clock.Id, false);
    }

    /// <summary>A smooth curve of 40 points around a value (the same every time: snapshots stay alike).</summary>
    private static IReadOnlyList<HistoryPoint> Curve(double middle, double swing, int seed, bool second = false)
    {
        var random = new Random(seed + 7);
        var now = AppClock.UtcNow;
        var points = new List<HistoryPoint>();
        double value = middle, other = middle / 5;
        for (var index = 0; index < 40; index++)
        {
            value = Math.Max(0, value + (random.NextDouble() - 0.5) * swing * 0.6 + (middle - value) * 0.25);
            other = Math.Max(0, other + (random.NextDouble() - 0.5) * swing * 0.15 + (middle / 5 - other) * 0.3);
            points.Add(new HistoryPoint(now.AddSeconds((index - 39) * 6), Math.Round(value, 2), second ? Math.Round(other, 2) : null));
        }

        return points;
    }
}
