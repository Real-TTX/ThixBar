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
    public static string HomeAssistantName => T("Zuhause", "Home");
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
            ("wohnzimmer", T("Wohnzimmer", "Living room"),
            [
                Entity("light.wohnzimmer_decke", T("Deckenlicht", "Ceiling light"), "on", "", Light(153)), Entity("light.wohnzimmer_stehlampe", T("Stehlampe", "Floor lamp"), "on", "", Light(89)),
                Entity("light.wohnzimmer_regal", T("Regal", "Shelf"), "off", "", Light(0)), Entity("switch.wohnzimmer_tv", T("Fernseher", "TV"), "on"),
                Entity("climate.wohnzimmer", T("Heizung", "Heating"), "heat", "", Thermostat("21.5", "22")), Entity("cover.wohnzimmer_rollo", T("Rollo", "Blind"), "open", "", ("current_position", "80")),
                Entity("media_player.wohnzimmer_sonos", T("Sonos Wohnzimmer", "Sonos living room"), "playing", "", ("media_title", "Clair de Lune"), ("volume_level", "0.32")),
                Entity("sensor.wohnzimmer_temperatur", T("Temperatur Wohnzimmer", "Living room temperature"), "21.5", "°C", Temperature()),
                Entity("sensor.wohnzimmer_luftfeuchte", T("Luftfeuchte Wohnzimmer", "Living room humidity"), "48", "%", ("device_class", "humidity"), ("unit_of_measurement", "%")),
                Entity("scene.wohnzimmer_kino", T("Kinoabend", "Movie night"), "2026-11-29T20:15:00+00:00"),
            ]),
            ("kueche", T("Küche", "Kitchen"),
            [
                Entity("light.kueche_decke", T("Küche Decke", "Kitchen ceiling"), "off", "", Light(0)), Entity("light.kueche_arbeitsplatte", T("Arbeitsplatte", "Worktop"), "on", "", Light(255)),
                Entity("switch.kaffeemaschine", T("Kaffeemaschine", "Coffee machine"), "off"), Entity("sensor.kueche_temperatur", T("Temperatur Küche", "Kitchen temperature"), "20.8", "°C", Temperature()),
                Entity("sensor.kuehlschrank_temperatur", T("Kühlschrank", "Fridge"), "4.2", "°C", ("unit_of_measurement", "°C")),
            ]),
            ("schlafzimmer", T("Schlafzimmer", "Bedroom"),
            [
                Entity("light.schlafzimmer_nachttisch", T("Nachttisch", "Nightstand"), "off", "", Light(0)), Entity("climate.schlafzimmer", T("Heizung Schlafzimmer", "Bedroom heating"), "heat", "", Thermostat("18.5", "18")),
                Entity("cover.schlafzimmer_rollo", T("Rollo Schlafzimmer", "Bedroom blind"), "closed", "", ("current_position", "0")),
                Entity("sensor.schlafzimmer_temperatur", T("Temperatur Schlafzimmer", "Bedroom temperature"), "18.5", "°C", Temperature()),
            ]),
            ("bad", T("Bad", "Bathroom"),
            [
                Entity("light.bad_spiegel", T("Spiegel", "Mirror"), "off", "", Light(0)), Entity("fan.bad_luefter", T("Lüfter", "Fan"), "off"),
                Entity("sensor.bad_luftfeuchte", T("Luftfeuchte Bad", "Bathroom humidity"), "61", "%", ("device_class", "humidity"), ("unit_of_measurement", "%")),
            ]),
            ("buero", T("Büro", "Office"),
            [
                Entity("light.buero_schreibtisch", T("Schreibtisch", "Desk"), "on", "", Light(204)), Entity("switch.steckdose_buero", T("Steckdose Büro", "Office plug"), "on"),
                Entity("sensor.steckdose_buero_leistung", T("Leistung Büro", "Office power"), "142.6", "W", ("device_class", "power"), ("unit_of_measurement", "W")),
                Entity("sensor.buero_co2", T("CO₂ Büro", "Office CO₂"), "640", "ppm", ("device_class", "carbon_dioxide"), ("unit_of_measurement", "ppm")),
                Entity("media_player.buero", T("Lautsprecher Büro", "Office speaker"), "idle"), Entity("sensor.buero_temperatur", T("Temperatur Büro", "Office temperature"), "22.1", "°C", Temperature()),
            ]),
            ("flur", T("Flur", "Hallway"),
            [
                Entity("light.flur", T("Flur", "Hallway"), "off", "", Light(0)), Entity("binary_sensor.haustuer", T("Haustür", "Front door"), "off", "", ("device_class", "door")),
                Entity("lock.haustuer", T("Haustürschloss", "Front door lock"), "locked"),
            ]),
        };
        EntityChoice[] elsewhere =
        [
            Entity("person.anna", "Anna", "home"), Entity("person.ben", "Ben", "not_home"), Entity("sun.sun", T("Sonne", "Sun"), "above_horizon"),
            Entity("weather.forecast_home", T("Wetter", "Weather"), "cloudy", "", ("temperature", "6.5")), Entity("sensor.strompreis", T("Strompreis", "Electricity price"), "0.31", "€/kWh", ("unit_of_measurement", "€/kWh")),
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
        // numbers and dates as the culture writes them: German "186,4 Mbit/s", "30.11. 14:05", "Montag, 30. November 2026"
        static string N(double value, int decimals, string unit) => $"{WidgetFormat.Number(value, decimals)} {unit}";
        var culture = WidgetFormat.Culture;
        var changed = new DateTime(2026, 11, 30, 14, 5, 0).ToString($"{HomeAssistantEntities.DayMonthPattern(culture)} {culture.DateTimeFormat.ShortTimePattern}", culture);
        List<ReadingDetail> line = [new("Download", N(186.4, 1, "Mbit/s")), new("Upload", N(12.7, 1, "Mbit/s")), new(T("Leitung", "Line"), $"{WidgetFormat.Number(292, 1)} / {N(46.7, 1, "Mbit/s")}"), new(T("Gelesen über", "Read via"), T("UPnP-Status", "UPnP status"))];
        return widget.TemplateId switch
        {
            "cpu-load" => (Each([new SourceValue { Value = 23, Unit = "%", Max = 100, Details = [new(T("Prozessor", "Processor"), N(23, 1, "%")), new(T("Kerne", "Cores"), "16")] }]), Curve(22, 14, 0)),
            "cpu-temperature" => (Each([new SourceValue { Value = 52, Unit = "°C", Min = 20, Max = 100, DefaultFormat = "{value}{unit}", Details = [new(T("Temperatur", "Temperature"), N(52, 1, "°C")), new(T("Höchstwert heute", "Highest today"), N(71, 1, "°C"))] }]), Curve(48, 8, 0)),
            "memory" => (Each([new SourceValue { Value = 68, Unit = "%", Max = 100, Details = [new(T("Belegt", "Used"), N(21.8, 1, "GB")), new(T("Frei", "Free"), N(10.2, 1, "GB")), new(T("Gesamt", "Total"), N(32, 1, "GB"))] }]), Curve(66, 4, 1)),
            "unifi-wan" => (Each(
                [new SourceValue { Value = 23.8, Unit = "Mbit/s", DefaultDecimals = 1, Details = [new("Upload", N(23.8, 1, "Mbit/s")), new("WAN", T("verbunden", "connected")), new("IP", "203.0.113.42"), new(T("Latenz", "Latency"), "8 ms"), new("Uptime", T("12 T 4 h", "12 d 4 h"))] }],
                [new SourceValue { Value = 124.6, Unit = "Mbit/s", DefaultDecimals = 1, Details = [new("Download", N(124.6, 1, "Mbit/s"))] }]), Curve(18, 12, 2, second: 95)),
            "disks" => (Each(
            [
                new SourceValue { Label = "C:", Value = 69, Unit = "%", Max = 100, Details = [new(T("Laufwerk", "Drive"), @"C:\"), new(T("Frei", "Free"), N(290.9, 1, "GB")), new(T("Gesamt", "Total"), N(931.5, 1, "GB"))] },
                new SourceValue { Label = "D:", Value = 26, Unit = "%", Max = 100, Details = [new(T("Laufwerk", "Drive"), @"D:\"), new(T("Frei", "Free"), N(2.7, 1, "TB")), new(T("Gesamt", "Total"), N(3.6, 1, "TB"))] },
            ]), []),
            "ps-service" => (Each([new SourceValue { Text = "Build OK", Status = WidgetStatus.Ok, DefaultFormat = "{text}", Details = [new("Pipeline", "ThixBar · main"), new(T("Dauer", "Duration"), "4 min 12 s")] }]), []),
            "ha-light" => (Each([new SourceValue
            {
                Value = 60, Unit = "%", Max = 100, Text = T("an · 60 %", "on · 60 %"), DefaultFormat = "{text}",
                Entities = [new EntityState { ConnectionId = home, EntityId = "light.wohnzimmer", Name = T("Wohnzimmer", "Living room"), State = "on", Brightness = 60, CanDim = true, Changed = changed }],
                Details = [new(T("Entität", "Entity"), T("Wohnzimmer", "Living room")), new(T("Zustand", "State"), T("an", "on")), new(T("Geändert", "Changed"), changed)],
            }]), []),
            "ha-room" => (Each([new SourceValue
            {
                Value = 21.5, Unit = "°C", Text = F("{0} °C · 2 Lichter an", "{0} °C · 2 lights on", WidgetFormat.Number(21.5, 1)), DefaultFormat = "{text}", DefaultDecimals = 1, Entities = Room(home),
                Details = [new(T("Raum", "Room"), T("Wohnzimmer", "Living room")), new(T("Temperatur", "Temperature"), N(21.5, 1, "°C")), new(T("Luftfeuchte", "Humidity"), N(48, 0, "%")), new(T("Lichter an", "Lights on"), T("2 von 3", "2 of 3"))],
            }]), Curve(21.3, 0.6, 6)),
            "ha-thermostat" => (Each([new SourceValue
            {
                Value = 21.5, Unit = "°C", Min = 7, Max = 30, Text = T("heizt", "heating"), DefaultDecimals = 1, Entities = [Room(home)[4]],
                Details = [new(T("Entität", "Entity"), T("Heizung", "Heating")), new(T("Zustand", "State"), T("heizt", "heating")), new(T("Soll", "Target"), N(22, 1, "°C"))],
            }]), Curve(21.2, 0.8, 7)),
            "ha-energy" => (Each([new SourceValue { Value = 1.42, Unit = "kW", DefaultDecimals = 2, Details = [new(T("Büro", "Office"), N(0.38, 2, "kW")), new(T("Wohnzimmer", "Living room"), N(1.04, 2, "kW"))] }]), Curve(1.2, 0.6, 4)),
            "ha-energy-flow" => (Each([.. EnergyDashboard.Values(Energy)]), EnergyCurve()),
            "world-clock" => (Each([new SourceValue { Text = "04:24", DefaultFormat = "{text}", Details = [new(T("Zeitzone", "Time zone"), "(UTC-05:00) Eastern Time"), new(T("Datum", "Date"), new DateTime(2026, 11, 30).ToString("D", culture))] }]), []),
            "fritz-speed" => (Each(
            [
                new SourceValue { Label = "Upload", Value = 12.7, Unit = "Mbit/s", Max = 46.7, DefaultIcon = "arrow-up", DefaultColor = WidgetColor.Blue, DefaultDecimals = 1, Details = line },
                new SourceValue { Label = "Download", Value = 186.4, Unit = "Mbit/s", Max = 292, DefaultIcon = "arrow-down", DefaultColor = WidgetColor.Green, DefaultDecimals = 1, Details = line },
            ]), Keyed(Curve(14, 18, 3, second: 170), "0:Upload", "0:Download")),
            "fritz-guest" => (Each([new SourceValue
            {
                Value = 1, Max = 1, Text = T("an", "on"), DefaultFormat = "{text}",
                Entities = [new EntityState { ConnectionId = fritzBox, EntityId = EntityState.FritzBoxGuestId, Name = T("Gästenetz „FRITZ!Box Gastzugang“", "Guest network “FRITZ!Box Gastzugang”"), State = "on" }],
                Details = [new(T("Gästenetz", "Guest network"), "FRITZ!Box Gastzugang"), new(T("Zustand", "State"), T("an", "on"))],
            }]), []),
            _ => (Each(), Curve(20, 10, 5)),
        };
    }

    /// <summary>The living room of the pictures: three lights, the TV, the heating, a blind, a scene, a sensor.</summary>
    private static IReadOnlyList<EntityState> Room(Guid connection) =>
    [
        new() { ConnectionId = connection, EntityId = "light.wohnzimmer_decke", Name = T("Deckenlicht", "Ceiling light"), State = "on", Brightness = 60, CanDim = true },
        new() { ConnectionId = connection, EntityId = "light.wohnzimmer_stehlampe", Name = T("Stehlampe", "Floor lamp"), State = "on", Brightness = 35, CanDim = true },
        new() { ConnectionId = connection, EntityId = "light.wohnzimmer_regal", Name = T("Regal", "Shelf"), State = "off", CanDim = false },
        new() { ConnectionId = connection, EntityId = "switch.wohnzimmer_tv", Name = T("Fernseher", "TV"), State = "on" },
        new()
        {
            ConnectionId = connection, EntityId = "climate.wohnzimmer", Name = T("Heizung", "Heating"), State = "heat", CurrentTemperature = 21.5, TargetTemperature = 22,
            MinTemperature = 7, MaxTemperature = 30, TemperatureStep = 0.5, HvacModes = ["off", "heat", "auto"],
        },
        new() { ConnectionId = connection, EntityId = "cover.wohnzimmer_rollo", Name = T("Rollo", "Blind"), State = "open", Position = 80 },
        new() { ConnectionId = connection, EntityId = "scene.wohnzimmer_kino", Name = T("Kinoabend", "Movie night"), State = "scening" },
        new() { ConnectionId = connection, EntityId = "sensor.wohnzimmer_luftfeuchte", Name = T("Luftfeuchte", "Humidity"), State = "48", Unit = "%" },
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
        ConnectionService.Create(new ConnectionInput { Name = T("Status-API", "Status API"), Kind = ConnectionKind.Web, Url = "https://status.example.com" });

        WidgetInput FromTemplate(string id) => TemplateService.InputFor(TemplateService.Find(id)!);
        WidgetService.Create(FromTemplate("cpu-load") with { Description = T("System · Prozessorlast als Kurve", "System · processor load as a graph") });
        WidgetService.Create(FromTemplate("memory") with { Name = T("Arbeitsspeicher", "Memory"), Description = T("System · Speicherauslastung", "System · memory use") });
        WidgetService.Create(FromTemplate("unifi-wan") with
        {
            Name = T("UniFi WAN-Bandbreite", "UniFi WAN bandwidth"), Description = T("UniFi · Upload und Download übereinander", "UniFi · upload and download stacked"),
            QuickActions = [new() { Kind = ActionKind.OpenUrl, Label = T("UniFi öffnen", "Open UniFi"), Icon = "external", Target = unifi.Url }, new() { Kind = ActionKind.Refresh, Label = T("Aktualisieren", "Refresh"), Icon = "refresh" }],
        });
        WidgetService.Create(FromTemplate("disks") with { Description = T("System · jedes Laufwerk als Balken", "System · every drive as a bar") });
        WidgetService.Create(FromTemplate("ps-service") with
        {
            Name = T("Build-Status", "Build status"), Description = T("PowerShell · eigenes Skript (Status)", "PowerShell · your own script (status)"), Platforms = WidgetPlatforms.All,
            Look = new() { Icon = "terminal", IconColor = WidgetColor.Violet, TextColor = WidgetColor.Green },
        });
        WidgetService.Create(FromTemplate("ha-light") with { Description = T("Home Assistant · Licht schalten und dimmen", "Home Assistant · switch and dim a light") });
        WidgetService.Create(FromTemplate("ha-room") with { Description = T("Home Assistant · Raum mit allem darin", "Home Assistant · a room with everything in it") });
        WidgetService.Create(FromTemplate("ha-energy-flow") with { Name = T("Energie", "Energy"), Description = T("Home Assistant · Energie-Dashboard (Solar, Haus, Netz, Akku)", "Home Assistant · energy dashboard (solar, home, grid, battery)") });
        WidgetService.Create(FromTemplate("ha-thermostat") with { Description = T("Home Assistant · Heizung im Wohnzimmer", "Home Assistant · heating in the living room") });
        var clock = WidgetService.Create(FromTemplate("world-clock") with { Description = T("Uhr · Zeitzone New York", "Clock · time zone New York") });
        WidgetService.SetEnabled(clock.Id, false);
        ConnectionService.Create(new ConnectionInput { Name = FritzBoxName, Kind = ConnectionKind.FritzBox, Url = "http://fritz.box", UserName = "thixbar", Secret = "sample-password" });
        WidgetService.Create(FromTemplate("fritz-speed") with { Description = T("FRITZ!Box · Download und Upload mit Kurve", "FRITZ!Box · download and upload with a graph") });
        WidgetService.Create(FromTemplate("fritz-guest") with { Description = T("FRITZ!Box · Gästenetz ein- und ausschalten", "FRITZ!Box · turn the guest network on and off") });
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
                Devices = [new(T("Wärmepumpe", "Heat pump"), 0.62, 5.8), new(T("Waschmaschine", "Washing machine"), 0.31, 0.9), new(T("Kühlschrank", "Fridge"), 0.08, 1.1), new("Server", 0.05, 1.2)],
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
        // the keys of the readings are the labels of the values (German "0:Haus", "0:Solar", "0:Netz", "0:Akku"): taken from the values, so they follow the language
        var keys = EnergyDashboard.Values(Energy).Select(value => $"0:{value.Label}").ToArray();
        return Enumerable.Range(0, 40).Select(index =>
        {
            var sun = 3.4 + Math.Sin(index / 6.0) * 0.5;
            var home = 1.2 + Math.Cos(index / 4.0) * 0.3;
            return new HistoryPoint(now.AddSeconds((index - 39) * 10), new Dictionary<string, double>
            {
                [keys[0]] = Math.Round(home, 2),
                [keys[1]] = Math.Round(sun, 2),
                [keys[2]] = Math.Round(home + 0.4 - sun, 2),
                [keys[3]] = 70 + index * 0.15,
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
