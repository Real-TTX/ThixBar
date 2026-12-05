using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// Sample data for the snapshots, the self test and the tests: four data sources (Home Assistant "Zuhause", UniFi "UDM Pro", the web service
/// "Status-API", a FRITZ!Box 7590 AX), the widgets of the pictures (CPU curve, RAM bar, UniFi WAN up/down, every drive, a PowerShell status, a light,
/// a room, the energy flow, a thermostat, a clock, the speed of the FRITZ!Box and its guest network as a switch) and their readings with a curve –
/// without asking any source. Everything lives in the data folder of the run (never the person's).
/// </summary>
public static class SampleData
{
    public const string HomeAssistantName = "Zuhause";
    public const string UniFiName = "UDM Pro";
    public const string FritzBoxName = "FRITZ!Box 7590 AX";

    /// <summary>Creates the data sources and widgets (once per data folder) and gives the engine their readings.</summary>
    public static void Create()
    {
        if (WidgetService.List().Count == 0)
        {
            CreateWidgets();
        }

        if (ConnectionService.OfKind(ConnectionKind.HomeAssistant).FirstOrDefault(connection => connection.Name == HomeAssistantName) is { } home)
        {
            HomeAssistantEntities.Remember(home.Id, Catalog());
        }

        UseReadings();
    }

    /// <summary>The home of the pictures as the entity picker knows it: six rooms with lights, heating, blinds, sensors, players – and a few in no room.</summary>
    public static HomeAssistantCatalog Catalog()
    {
        static EntityChoice Entity(string id, string name, string state, string unit = "", params (string Name, string Value)[] attributes) =>
            new(id, name) { State = state, Unit = unit, Attributes = attributes.Select(attribute => new EntityAttribute(attribute.Name, attribute.Value)).ToList() };
        (string, string)[] Temperature() => [("device_class", "temperature"), ("state_class", "measurement"), ("unit_of_measurement", "°C")];
        (string, string)[] Thermostat(string current, string target) =>
            [("current_temperature", current), ("hvac_modes", "[\"off\",\"heat\",\"auto\"]"), ("max_temp", "30"), ("min_temp", "7"), ("target_temp_step", "0.5"), ("temperature", target)];
        (string, string)[] Light(int brightness) => brightness > 0 ? [("brightness", $"{brightness}"), ("color_mode", "brightness"), ("supported_color_modes", "[\"brightness\"]")] : [("supported_color_modes", "[\"brightness\"]")];

        var rooms = new (string Id, string Name, EntityChoice[] Entities)[]
        {
            ("wohnzimmer", "Wohnzimmer",
            [
                Entity("light.wohnzimmer_decke", "Deckenlicht", "on", "", Light(153)), Entity("light.wohnzimmer_stehlampe", "Stehlampe", "on", "", Light(89)),
                Entity("light.wohnzimmer_regal", "Regal", "off", "", Light(0)), Entity("switch.wohnzimmer_tv", "Fernseher", "on"),
                Entity("climate.wohnzimmer", "Heizung", "heat", "", Thermostat("21.5", "22")), Entity("cover.wohnzimmer_rollo", "Rollo", "open", "", ("current_position", "80")),
                Entity("media_player.wohnzimmer_sonos", "Sonos Wohnzimmer", "playing", "", ("media_title", "Clair de Lune"), ("volume_level", "0.32")),
                Entity("sensor.wohnzimmer_temperatur", "Temperatur Wohnzimmer", "21.5", "°C", Temperature()),
                Entity("sensor.wohnzimmer_luftfeuchte", "Luftfeuchte Wohnzimmer", "48", "%", ("device_class", "humidity"), ("unit_of_measurement", "%")),
                Entity("scene.wohnzimmer_kino", "Kinoabend", "2026-11-29T20:15:00+00:00"),
            ]),
            ("kueche", "Küche",
            [
                Entity("light.kueche_decke", "Küche Decke", "off", "", Light(0)), Entity("light.kueche_arbeitsplatte", "Arbeitsplatte", "on", "", Light(255)),
                Entity("switch.kaffeemaschine", "Kaffeemaschine", "off"), Entity("sensor.kueche_temperatur", "Temperatur Küche", "20.8", "°C", Temperature()),
                Entity("sensor.kuehlschrank_temperatur", "Kühlschrank", "4.2", "°C", ("unit_of_measurement", "°C")),
            ]),
            ("schlafzimmer", "Schlafzimmer",
            [
                Entity("light.schlafzimmer_nachttisch", "Nachttisch", "off", "", Light(0)), Entity("climate.schlafzimmer", "Heizung Schlafzimmer", "heat", "", Thermostat("18.5", "18")),
                Entity("cover.schlafzimmer_rollo", "Rollo Schlafzimmer", "closed", "", ("current_position", "0")),
                Entity("sensor.schlafzimmer_temperatur", "Temperatur Schlafzimmer", "18.5", "°C", Temperature()),
            ]),
            ("bad", "Bad",
            [
                Entity("light.bad_spiegel", "Spiegel", "off", "", Light(0)), Entity("fan.bad_luefter", "Lüfter", "off"),
                Entity("sensor.bad_luftfeuchte", "Luftfeuchte Bad", "61", "%", ("device_class", "humidity"), ("unit_of_measurement", "%")),
            ]),
            ("buero", "Büro",
            [
                Entity("light.buero_schreibtisch", "Schreibtisch", "on", "", Light(204)), Entity("switch.steckdose_buero", "Steckdose Büro", "on"),
                Entity("sensor.steckdose_buero_leistung", "Leistung Büro", "142.6", "W", ("device_class", "power"), ("unit_of_measurement", "W")),
                Entity("sensor.buero_co2", "CO₂ Büro", "640", "ppm", ("device_class", "carbon_dioxide"), ("unit_of_measurement", "ppm")),
                Entity("media_player.buero", "Lautsprecher Büro", "idle"), Entity("sensor.buero_temperatur", "Temperatur Büro", "22.1", "°C", Temperature()),
            ]),
            ("flur", "Flur",
            [
                Entity("light.flur", "Flur", "off", "", Light(0)), Entity("binary_sensor.haustuer", "Haustür", "off", "", ("device_class", "door")),
                Entity("lock.haustuer", "Haustürschloss", "locked"),
            ]),
        };
        EntityChoice[] elsewhere =
        [
            Entity("person.anna", "Anna", "home"), Entity("person.ben", "Ben", "not_home"), Entity("sun.sun", "Sonne", "above_horizon"),
            Entity("weather.forecast_home", "Wetter", "cloudy", "", ("temperature", "6.5")), Entity("sensor.strompreis", "Strompreis", "0.31", "€/kWh", ("unit_of_measurement", "€/kWh")),
        ];
        return HomeAssistantEntities.CatalogOf(
            rooms.SelectMany(room => room.Entities).Concat(elsewhere),
            rooms.Select(room => (room.Id, room.Name, (IReadOnlyList<string>)room.Entities.Select(entity => entity.EntityId).ToList())).ToList());
    }

    /// <summary>The readings of the sample widgets (with a curve of 40 points), as if every source had answered.</summary>
    public static void UseReadings()
    {
        var widgets = WidgetService.Shown();
        var readings = new List<WidgetReading>();
        var histories = new Dictionary<Guid, IReadOnlyList<HistoryPoint>>();
        foreach (var widget in widgets)
        {
            var (results, history) = SampleValue(widget);
            readings.Add(WidgetFormat.Compose(widget, results, AppClock.UtcNow));
            if (history.Count > 0)
            {
                histories[widget.Id] = history;
            }
        }

        WidgetEngine.UseReadings(widgets, readings, histories);
    }

    /// <summary>What the sources of a sample widget "answer", with a curve.</summary>
    public static (IReadOnlyList<ValueResult> Results, IReadOnlyList<HistoryPoint> History) SampleValue(Widget widget)
    {
        IReadOnlyList<ValueResult> Each(params SourceValue[][] answers) =>
            widget.Values.Select((value, index) => new ValueResult(value, index < answers.Length ? answers[index] : [new SourceValue { Value = 23, Unit = "%", Max = 100 }])).ToList();
        var home = widget.Values.FirstOrDefault(value => value.Source == WidgetSource.HomeAssistant)?.HomeAssistant.ConnectionId ?? Guid.Empty;
        var fritzBox = widget.Values.FirstOrDefault(value => value.Source == WidgetSource.FritzBox)?.FritzBox.ConnectionId ?? Guid.Empty;
        List<ReadingDetail> line = [new("Download", "186,4 Mbit/s"), new("Upload", "12,7 Mbit/s"), new("Leitung", "292,0 / 46,7 Mbit/s"), new("Gelesen über", "UPnP-Status")];
        return widget.TemplateId switch
        {
            "cpu-load" => (Each([new SourceValue { Value = 23, Unit = "%", Max = 100, Details = [new("Prozessor", "23,0 %"), new("Kerne", "16")] }]), Curve(22, 14, 0)),
            "cpu-temperature" => (Each([new SourceValue { Value = 52, Unit = "°C", Min = 20, Max = 100, DefaultFormat = "{value}{unit}", Details = [new("Temperatur", "52,0 °C"), new("Höchstwert heute", "71,0 °C")] }]), Curve(48, 8, 0)),
            "memory" => (Each([new SourceValue { Value = 68, Unit = "%", Max = 100, Details = [new("Belegt", "21,8 GB"), new("Frei", "10,2 GB"), new("Gesamt", "32,0 GB")] }]), Curve(66, 4, 1)),
            "unifi-wan" => (Each(
                [new SourceValue { Value = 23.8, Unit = "Mbit/s", DefaultDecimals = 1, Details = [new("Upload", "23,8 Mbit/s"), new("WAN", "verbunden"), new("IP", "203.0.113.42"), new("Latenz", "8 ms"), new("Uptime", "12 T 4 h")] }],
                [new SourceValue { Value = 124.6, Unit = "Mbit/s", DefaultDecimals = 1, Details = [new("Download", "124,6 Mbit/s")] }]), Curve(18, 12, 2, second: 95)),
            "disks" => (Each(
            [
                new SourceValue { Label = "C:", Value = 69, Unit = "%", Max = 100, Details = [new("Laufwerk", @"C:\"), new("Frei", "290,9 GB"), new("Gesamt", "931,5 GB")] },
                new SourceValue { Label = "D:", Value = 26, Unit = "%", Max = 100, Details = [new("Laufwerk", @"D:\"), new("Frei", "2,7 TB"), new("Gesamt", "3,6 TB")] },
            ]), []),
            "ps-service" => (Each([new SourceValue { Text = "Build OK", Status = WidgetStatus.Ok, DefaultFormat = "{text}", Details = [new("Pipeline", "ThixBar · main"), new("Dauer", "4 min 12 s")] }]), []),
            "ha-light" => (Each([new SourceValue
            {
                Value = 60, Unit = "%", Max = 100, Text = "an · 60 %", DefaultFormat = "{text}",
                Entities = [new EntityState { ConnectionId = home, EntityId = "light.wohnzimmer", Name = "Wohnzimmer", State = "on", Brightness = 60, CanDim = true, Changed = "30.11. 14:05" }],
                Details = [new("Entität", "Wohnzimmer"), new("Zustand", "an"), new("Geändert", "30.11. 14:05")],
            }]), []),
            "ha-room" => (Each([new SourceValue
            {
                Value = 21.5, Unit = "°C", Text = "21,5 °C · 2 Lichter an", DefaultFormat = "{text}", DefaultDecimals = 1, Entities = Room(home),
                Details = [new("Raum", "Wohnzimmer"), new("Temperatur", "21,5 °C"), new("Luftfeuchte", "48 %"), new("Lichter an", "2 von 3")],
            }]), Curve(21.3, 0.6, 6)),
            "ha-thermostat" => (Each([new SourceValue
            {
                Value = 21.5, Unit = "°C", Min = 7, Max = 30, Text = "heizt", DefaultDecimals = 1, Entities = [Room(home)[4]],
                Details = [new("Entität", "Heizung"), new("Zustand", "heizt"), new("Soll", "22,0 °C")],
            }]), Curve(21.2, 0.8, 7)),
            "ha-energy" => (Each([new SourceValue { Value = 1.42, Unit = "kW", DefaultDecimals = 2, Details = [new("Büro", "0,38 kW"), new("Wohnzimmer", "1,04 kW")] }]), Curve(1.2, 0.6, 4)),
            "ha-energy-flow" => (Each([.. EnergyDashboard.Values(Energy)]), EnergyCurve()),
            "world-clock" => (Each([new SourceValue { Text = "04:24", DefaultFormat = "{text}", Details = [new("Zeitzone", "(UTC-05:00) Eastern Time"), new("Datum", "Montag, 30. November 2026")] }]), []),
            "fritz-speed" => (Each(
            [
                new SourceValue { Label = "Upload", Value = 12.7, Unit = "Mbit/s", Max = 46.7, DefaultIcon = "arrow-up", DefaultColor = WidgetColor.Blue, DefaultDecimals = 1, Details = line },
                new SourceValue { Label = "Download", Value = 186.4, Unit = "Mbit/s", Max = 292, DefaultIcon = "arrow-down", DefaultColor = WidgetColor.Green, DefaultDecimals = 1, Details = line },
            ]), Keyed(Curve(14, 18, 3, second: 170), "0:Upload", "0:Download")),
            "fritz-guest" => (Each([new SourceValue
            {
                Value = 1, Max = 1, Text = "an", DefaultFormat = "{text}",
                Entities = [new EntityState { ConnectionId = fritzBox, EntityId = EntityState.FritzBoxGuestId, Name = "Gästenetz „FRITZ!Box Gastzugang“", State = "on" }],
                Details = [new("Gästenetz", "FRITZ!Box Gastzugang"), new("Zustand", "an")],
            }]), []),
            _ => (Each(), Curve(20, 10, 5)),
        };
    }

    /// <summary>The living room of the pictures: three lights, the TV, the heating, a blind, a scene, a sensor.</summary>
    private static IReadOnlyList<EntityState> Room(Guid connection) =>
    [
        new() { ConnectionId = connection, EntityId = "light.wohnzimmer_decke", Name = "Deckenlicht", State = "on", Brightness = 60, CanDim = true },
        new() { ConnectionId = connection, EntityId = "light.wohnzimmer_stehlampe", Name = "Stehlampe", State = "on", Brightness = 35, CanDim = true },
        new() { ConnectionId = connection, EntityId = "light.wohnzimmer_regal", Name = "Regal", State = "off", CanDim = false },
        new() { ConnectionId = connection, EntityId = "switch.wohnzimmer_tv", Name = "Fernseher", State = "on" },
        new()
        {
            ConnectionId = connection, EntityId = "climate.wohnzimmer", Name = "Heizung", State = "heat", CurrentTemperature = 21.5, TargetTemperature = 22,
            MinTemperature = 7, MaxTemperature = 30, TemperatureStep = 0.5, HvacModes = ["off", "heat", "auto"],
        },
        new() { ConnectionId = connection, EntityId = "cover.wohnzimmer_rollo", Name = "Rollo", State = "open", Position = 80 },
        new() { ConnectionId = connection, EntityId = "scene.wohnzimmer_kino", Name = "Kinoabend", State = "scening" },
        new() { ConnectionId = connection, EntityId = "sensor.wohnzimmer_luftfeuchte", Name = "Luftfeuchte", State = "48", Unit = "%" },
    ];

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
        WidgetService.Create(FromTemplate("cpu-load") with { Description = "System · Prozessorlast als Kurve" });
        WidgetService.Create(FromTemplate("memory") with { Name = "Arbeitsspeicher", Description = "System · Speicherauslastung" });
        WidgetService.Create(FromTemplate("unifi-wan") with
        {
            Name = "UniFi WAN-Bandbreite", Description = "UniFi · Upload und Download übereinander",
            QuickActions = [new() { Kind = ActionKind.OpenUrl, Label = "UniFi öffnen", Icon = "external", Target = unifi.Url }, new() { Kind = ActionKind.Refresh, Label = "Aktualisieren", Icon = "refresh" }],
        });
        WidgetService.Create(FromTemplate("disks") with { Description = "System · jedes Laufwerk als Balken" });
        WidgetService.Create(FromTemplate("ps-service") with
        {
            Name = "Build-Status", Description = "PowerShell · eigenes Skript (Status)", Platforms = WidgetPlatforms.All,
            Look = new() { Icon = "terminal", IconColor = WidgetColor.Violet, TextColor = WidgetColor.Green },
        });
        WidgetService.Create(FromTemplate("ha-light") with { Description = "Home Assistant · Licht schalten und dimmen" });
        WidgetService.Create(FromTemplate("ha-room") with { Description = "Home Assistant · Raum mit allem darin" });
        WidgetService.Create(FromTemplate("ha-energy-flow") with { Name = "Energie", Description = "Home Assistant · Energie-Dashboard (Solar, Haus, Netz, Akku)" });
        WidgetService.Create(FromTemplate("ha-thermostat") with { Description = "Home Assistant · Heizung im Wohnzimmer" });
        var clock = WidgetService.Create(FromTemplate("world-clock") with { Description = "Uhr · Zeitzone New York" });
        WidgetService.SetEnabled(clock.Id, false);
        ConnectionService.Create(new ConnectionInput { Name = FritzBoxName, Kind = ConnectionKind.FritzBox, Url = "http://fritz.box", UserName = "thixbar", Secret = "sample-password" });
        WidgetService.Create(FromTemplate("fritz-speed") with { Description = "FRITZ!Box · Download und Upload mit Kurve" });
        WidgetService.Create(FromTemplate("fritz-guest") with { Description = "FRITZ!Box · Gästenetz ein- und ausschalten" });
    }

    /// <summary>
    /// The home of the pictures in the afternoon of a sunny day: the sun gives 3,4 kW, the home uses 1,2 kW, 1,8 kW go into the grid, the battery
    /// (76 %) takes 0,4 kW – and the day so far: the battery through the night, the grid in the morning, the sun from eight.
    /// </summary>
    private static EnergyFlow Energy
    {
        get
        {
            var day = SunnyDay();
            return new EnergyFlow
            {
                HasGrid = true,
                HasSolar = true,
                HasBattery = true,
                HasLive = true,
                HasToday = true,
                Now = EnergyDashboard.Split(3.4, 0, 1.8, 0, 0.4),
                Today = EnergyDashboard.Sum(day.Hours.Select(hour => hour.Figures)),
                BatteryLevel = 76,
                GasToday = 2.41,
                GasUnit = "m³",
                Devices = [new("Wärmepumpe", 0.62, 5.8), new("Waschmaschine", 0.31, 0.9), new("Kühlschrank", 0.08, 1.1), new("Server", 0.05, 1.2)],
                Day = day,
            };
        }
    }

    /// <summary>
    /// A sunny day until 14:25 every five minutes (the same every time): the sun from eight to four (5,4 kW at most), the home with its base load,
    /// breakfast, the heat pump, lunch and the washing machine; a battery of 10 kWh feeds the home until 10 % and charges with up to 1,3 kW
    /// (0,4 kW from half past one); the grid takes and gives the rest. The hours are added up from the curve.
    /// </summary>
    private static EnergyDay SunnyDay()
    {
        var start = new DateTimeOffset(AppClock.Today);
        var curve = new List<EnergyPoint>();
        var level = 55.0;
        for (var step = 0; step < 174; step++)
        {
            var hour = step / 12.0;
            var solar = hour is > 8 and < 16.4 ? 5.4 * Math.Pow(Math.Sin(Math.PI * (hour - 8) / 8.4), 1.15) * (1 + 0.03 * Math.Sin(hour * 9)) : 0;
            var home = 0.32 + 0.04 * Math.Sin(hour * 5)
                       + (hour is >= 6.5 and < 8 ? 1.3 : 0)
                       + (hour is >= 5 and < 7 or >= 13 and < 14 ? 0.8 : 0)
                       + (hour is >= 12 and < 12.75 ? 1.6 : 0)
                       + (hour is >= 14 and < 15.5 ? 0.8 : 0);
            var need = home - solar;
            double battery, grid;
            if (need > 0)
            {
                battery = Math.Min(need, Math.Min(3, Math.Max(0, (level - 10) / 100 * 10 * 12)));
                grid = need - battery;
            }
            else
            {
                battery = -Math.Min(-need, hour < 13.5 ? 1.3 : 0.4);
                grid = need - battery;
            }

            curve.Add(new EnergyPoint
            {
                Time = start.AddMinutes(step * 5),
                Solar = Math.Round(solar, 3),
                Grid = Math.Round(grid, 3),
                Battery = Math.Round(battery, 3),
                Home = Math.Round(home, 3),
                BatteryLevel = Math.Round(level, 1),
            });
            level -= battery / 12 / 10 * 100;
        }

        var hours = curve.GroupBy(point => (int)(point.Time - start).TotalHours).Select(group =>
        {
            double Kwh(Func<EnergyPoint, double> power) => group.Sum(power) / 12;
            var figures = EnergyDashboard.Split(
                Kwh(point => point.Solar ?? 0), Kwh(point => Math.Max(0, point.Grid ?? 0)), Kwh(point => Math.Max(0, -(point.Grid ?? 0))),
                Kwh(point => Math.Max(0, point.Battery ?? 0)), Kwh(point => Math.Max(0, -(point.Battery ?? 0))));
            return new EnergyHour(start.AddHours(group.Key), figures);
        }).ToList();
        return new EnergyDay { Start = start, End = new DateTimeOffset(AppClock.Today.AddDays(1)), Curve = curve, Hours = hours };
    }

    /// <summary>The curves of the energy widget: the home, the sun, the grid (into it is below zero), the battery's charge.</summary>
    private static IReadOnlyList<HistoryPoint> EnergyCurve()
    {
        var now = AppClock.UtcNow;
        return Enumerable.Range(0, 40).Select(index =>
        {
            var sun = 3.4 + Math.Sin(index / 6.0) * 0.5;
            var home = 1.2 + Math.Cos(index / 4.0) * 0.3;
            return new HistoryPoint(now.AddSeconds((index - 39) * 10), new Dictionary<string, double>
            {
                ["0:Haus"] = Math.Round(home, 2),
                ["0:Solar"] = Math.Round(sun, 2),
                ["0:Netz"] = Math.Round(home + 0.4 - sun, 2),
                ["0:Akku"] = 70 + index * 0.15,
            });
        }).ToList();
    }

    /// <summary>The curves of a sample under the keys of its readings (a value with two answers: "0:Upload", "0:Download").</summary>
    private static IReadOnlyList<HistoryPoint> Keyed(IReadOnlyList<HistoryPoint> points, string first, string second) =>
        points.Select(point => new HistoryPoint(point.Time, new Dictionary<string, double>
        {
            [first] = point.Value ?? 0,
            [second] = point.Value2 ?? 0,
        })).ToList();

    /// <summary>A smooth curve of 40 points around a value, and a second one when asked (the same every time: snapshots stay alike).</summary>
    private static IReadOnlyList<HistoryPoint> Curve(double middle, double swing, int seed, double? second = null)
    {
        var random = new Random(seed + 7);
        var now = AppClock.UtcNow;
        var points = new List<HistoryPoint>();
        double value = middle, other = second ?? 0;
        for (var index = 0; index < 40; index++)
        {
            value = Math.Max(0, value + (random.NextDouble() - 0.5) * swing * 0.6 + (middle - value) * 0.25);
            if (second is { } otherMiddle)
            {
                other = Math.Max(0, other + (random.NextDouble() - 0.5) * otherMiddle * 0.4 + (otherMiddle - other) * 0.3);
            }

            points.Add(second is null ? new HistoryPoint(now.AddSeconds((index - 39) * 6), Math.Round(value, 2)) : new HistoryPoint(now.AddSeconds((index - 39) * 6), Math.Round(value, 2), Math.Round(other, 2)));
        }

        return points;
    }
}
