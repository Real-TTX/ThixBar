using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// The energy dashboard of Home Assistant as a widget – nothing to set up: what the person configured there (grid, solar, battery, home, gas,
/// water, devices; <c>energy/get_prefs</c> over WebSocket, kept 10 minutes) is read as it is. The power of this moment comes from the power sensors
/// of the dashboard (<c>stat_rate</c>, Home Assistant 2025.12 and later: one template call for all of them), the energy of today from its statistics
/// (<c>recorder/statistics_during_period</c>, hourly like the dashboard, kept 5 minutes) and, in the same call, the power curve of today (the means
/// of the power sensors every five minutes) for the charts of the window. The flows between the sources are worked out with the formulas of Home
/// Assistant's frontend (per hour for today), so the numbers match its dashboard.
/// </summary>
public static class EnergyDashboard
{
    private static readonly TimeSpan PrefsCacheTime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan TodayCacheTime = TimeSpan.FromMinutes(5);
    private static readonly ConcurrentDictionary<Guid, (EnergyPrefs Prefs, DateTimeOffset When)> Prefs = new();
    private static readonly ConcurrentDictionary<Guid, (TodayFigures Today, DateTimeOffset When, DateOnly Day)> Todays = new();

    /// <summary>Tests: forget what was read.</summary>
    internal static void ResetForTests()
    {
        Prefs.Clear();
        Todays.Clear();
    }

    /// <summary>The values of the energy dashboard: the home, the sun, the grid (+ draws, − feeds in) and the battery – each carrying the whole flow.</summary>
    internal static async Task<IReadOnlyList<SourceValue>> ReadAsync(Connection connection, string token, CancellationToken cancellationToken)
    {
        var prefs = await PrefsAsync(connection, token, cancellationToken);
        var live = await LiveAsync(connection, token, prefs, cancellationToken);
        var (today, error) = await TodayAsync(connection, token, prefs, cancellationToken);
        var flow = Flow(prefs, live, today);
        if (!flow.HasLive && !flow.HasToday && error is not null)
        {
            // nothing to show but zeros: the widget says why instead
            throw new SourceException(F("Die Statistik des Energie-Dashboards konnte nicht gelesen werden: {0}", "The statistics of the energy dashboard could not be read: {0}", error));
        }

        return Values(flow);
    }

    /// <summary>Forgets what was read for a data source (it was changed or deleted).</summary>
    internal static void Forget(Guid connectionId)
    {
        Prefs.TryRemove(connectionId, out _);
        Todays.TryRemove(connectionId, out _);
    }

    // ---- The flows ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The flows between sun, grid, battery and home – the formulas of Home Assistant's frontend (energy.ts, computeConsumptionData). Every input is
    /// at least 0; <paramref name="home"/> is what the home uses when it is measured (else it is what comes in less what goes out).
    /// </summary>
    public static EnergyFigures Split(double solar, double fromGrid, double toGrid, double fromBattery, double toBattery, double? home = null)
    {
        (solar, fromGrid, toGrid, fromBattery, toBattery) = (Math.Max(0, solar), Math.Max(0, fromGrid), Math.Max(0, toGrid), Math.Max(0, fromBattery), Math.Max(0, toBattery));
        var used = home is { } measured ? Math.Max(0, measured) : fromGrid + solar + fromBattery - toGrid - toBattery;
        var left = Math.Max(used, 0);
        var (sun, gridIn, gridOut, batteryOut, batteryIn) = (solar, fromGrid, toGrid, fromBattery, toBattery);

        // what the grid gives beyond the home's need went into the battery
        var gridToBattery = Math.Max(0, Math.Min(batteryIn, gridIn - left));
        batteryIn -= gridToBattery;
        gridIn -= gridToBattery;
        var solarToBattery = Math.Min(sun, batteryIn);
        batteryIn -= solarToBattery;
        sun -= solarToBattery;
        var solarToGrid = Math.Min(sun, gridOut);
        gridOut -= solarToGrid;
        sun -= solarToGrid;
        var batteryToGrid = Math.Min(batteryOut, gridOut);
        batteryOut -= batteryToGrid;
        gridOut -= batteryToGrid;
        var more = Math.Min(gridIn, batteryIn);
        gridToBattery += more;
        gridIn -= more;
        var solarToHome = Math.Min(left, sun);
        left -= solarToHome;
        var batteryToHome = Math.Min(batteryOut, left);
        left -= batteryToHome;
        var gridToHome = Math.Min(left, gridIn);
        return new EnergyFigures
        {
            Solar = solar,
            GridImport = fromGrid,
            GridExport = toGrid,
            BatteryOut = fromBattery,
            BatteryIn = toBattery,
            Home = Math.Max(used, 0),
            SolarToHome = solarToHome,
            SolarToGrid = solarToGrid,
            SolarToBattery = solarToBattery,
            GridToHome = gridToHome,
            GridToBattery = gridToBattery,
            BatteryToHome = batteryToHome,
            BatteryToGrid = batteryToGrid,
        };
    }

    /// <summary>What a battery measured per direction (Home Assistant 2026.12) took from the grid and the sun and gave the home and the grid.</summary>
    public readonly record struct BatteryFlows(double FromGrid, double FromSolar, double ToHome, double ToGrid)
    {
        public bool Any => FromGrid > 0 || FromSolar > 0 || ToHome > 0 || ToGrid > 0;
    }

    /// <summary>
    /// The flows with a battery measured per direction – like Home Assistant's computeConsumptionSingle: the measured flows stay as they are, only
    /// the rest is worked out (<paramref name="fromBattery"/> / <paramref name="toBattery"/>: batteries measured as a whole).
    /// </summary>
    public static EnergyFigures Split(double solar, double fromGrid, double toGrid, double fromBattery, double toBattery, double? home, BatteryFlows measured)
    {
        if (!measured.Any)
        {
            return Split(solar, fromGrid, toGrid, fromBattery, toBattery, home);
        }

        (solar, fromGrid, toGrid, fromBattery, toBattery) = (Math.Max(0, solar), Math.Max(0, fromGrid), Math.Max(0, toGrid), Math.Max(0, fromBattery), Math.Max(0, toBattery));
        var (gridToBattery, solarToBattery, batteryToHome, batteryToGrid) = (Math.Max(0, measured.FromGrid), Math.Max(0, measured.FromSolar), Math.Max(0, measured.ToHome), Math.Max(0, measured.ToGrid));
        var into = toBattery + gridToBattery + solarToBattery;
        var outOf = fromBattery + batteryToHome + batteryToGrid;
        var used = home is { } measuredHome ? Math.Max(0, measuredHome) : fromGrid + solar + outOf - toGrid - into;
        var rest = Split(Math.Max(0, solar - solarToBattery), Math.Max(0, fromGrid - gridToBattery), Math.Max(0, toGrid - batteryToGrid), fromBattery, toBattery, Math.Max(0, used - batteryToHome));
        return rest with
        {
            Solar = solar,
            GridImport = fromGrid,
            GridExport = toGrid,
            BatteryOut = outOf,
            BatteryIn = into,
            Home = Math.Max(0, used),
            GridToBattery = rest.GridToBattery + gridToBattery,
            SolarToBattery = rest.SolarToBattery + solarToBattery,
            BatteryToHome = rest.BatteryToHome + batteryToHome,
            BatteryToGrid = rest.BatteryToGrid + batteryToGrid,
        };
    }

    /// <summary>The figures of several hours added up.</summary>
    public static EnergyFigures Sum(IEnumerable<EnergyFigures> hours) => hours.Aggregate(new EnergyFigures(), (total, hour) => new EnergyFigures
    {
        Solar = total.Solar + hour.Solar,
        GridImport = total.GridImport + hour.GridImport,
        GridExport = total.GridExport + hour.GridExport,
        BatteryOut = total.BatteryOut + hour.BatteryOut,
        BatteryIn = total.BatteryIn + hour.BatteryIn,
        Home = total.Home + hour.Home,
        SolarToHome = total.SolarToHome + hour.SolarToHome,
        SolarToGrid = total.SolarToGrid + hour.SolarToGrid,
        SolarToBattery = total.SolarToBattery + hour.SolarToBattery,
        GridToHome = total.GridToHome + hour.GridToHome,
        GridToBattery = total.GridToBattery + hour.GridToBattery,
        BatteryToHome = total.BatteryToHome + hour.BatteryToHome,
        BatteryToGrid = total.BatteryToGrid + hour.BatteryToGrid,
    });

    /// <summary>How much of what the home used did not come from the grid (0–1; null: nothing used) – 1 − import / use, like Home Assistant's gauge.</summary>
    public static double? SelfSufficiency(EnergyFigures figures) => figures.Home > 0.0005 ? 1 - Math.Min(1, figures.GridImport / figures.Home) : null;

    // ---- What the dashboard is made of --------------------------------------------------------------------------------

    /// <summary>The statistics (kWh, m³) and power sensors (W, kW) of the energy dashboard.</summary>
    internal sealed record EnergyPrefs
    {
        public List<string> GridImport { get; } = [];

        public List<string> GridExport { get; } = [];

        public List<string> GridPower { get; } = [];

        public List<string> Solar { get; } = [];

        public List<string> SolarPower { get; } = [];

        public List<string> BatteryOut { get; } = [];

        public List<string> BatteryIn { get; } = [];

        public List<string> BatteryPower { get; } = [];

        /// <summary>A battery measured per direction (2026.12): what it took from the grid and the sun, what it gave the home and the grid.</summary>
        public List<string> BatteryFromGrid { get; } = [];

        public List<string> BatteryFromSolar { get; } = [];

        public List<string> BatteryToHome { get; } = [];

        public List<string> BatteryToGrid { get; } = [];

        public List<string> BatteryLevel { get; } = [];

        public List<string> Home { get; } = [];

        public List<string> HomePower { get; } = [];

        public List<string> Gas { get; } = [];

        public List<string> Water { get; } = [];

        public List<(string Name, string Energy, string Power)> Devices { get; } = [];

        public bool HasGrid => GridImport.Count + GridExport.Count + GridPower.Count > 0;

        public bool HasSolar => Solar.Count + SolarPower.Count > 0;

        public bool HasBattery => BatteryOut.Count + BatteryIn.Count + BatteryPower.Count + BatteryLevel.Count
                                  + BatteryFromGrid.Count + BatteryFromSolar.Count + BatteryToHome.Count + BatteryToGrid.Count > 0;

        /// <summary>The power sensors of the flow (grid, sun, battery, home) – the devices' do not make "now".</summary>
        public IEnumerable<string> SourcePowerSensors => GridPower.Concat(SolarPower).Concat(BatteryPower).Concat(HomePower);

        public IEnumerable<string> PowerSensors => SourcePowerSensors.Concat(Devices.Select(device => device.Power)).Where(id => id.Length > 0);

        public IEnumerable<string> EnergyStatistics => GridImport.Concat(GridExport).Concat(Solar).Concat(BatteryOut).Concat(BatteryIn)
            .Concat(BatteryFromGrid).Concat(BatteryFromSolar).Concat(BatteryToHome).Concat(BatteryToGrid).Concat(Home)
            .Concat(Gas).Concat(Water).Concat(Devices.Select(device => device.Energy)).Where(id => id.Length > 0);
    }

    /// <summary>
    /// What <c>energy/get_prefs</c> answered: every source type of today's Home Assistant (a grid per connection, 2026.3) and of older ones (one grid
    /// with flow_from / flow_to / power), batteries measured as a whole or per direction (2026.12), the home (2026.11), devices.
    /// </summary>
    internal static EnergyPrefs ParsePrefs(JsonElement prefs)
    {
        var parsed = new EnergyPrefs();
        foreach (var source in Items(prefs, "energy_sources"))
        {
            switch (Text(source, "type"))
            {
                case "grid":
                    Add(parsed.GridImport, Text(source, "stat_energy_from"));
                    Add(parsed.GridExport, Text(source, "stat_energy_to"));
                    Add(parsed.GridPower, Text(source, "stat_rate"));
                    foreach (var flow in Items(source, "flow_from"))
                    {
                        Add(parsed.GridImport, Text(flow, "stat_energy_from"));
                    }

                    foreach (var flow in Items(source, "flow_to"))
                    {
                        Add(parsed.GridExport, Text(flow, "stat_energy_to"));
                    }

                    foreach (var power in Items(source, "power"))
                    {
                        Add(parsed.GridPower, Text(power, "stat_rate"));
                    }

                    break;
                case "solar":
                    Add(parsed.Solar, Text(source, "stat_energy_from"));
                    Add(parsed.SolarPower, Text(source, "stat_rate"));
                    break;
                case "battery":
                    // out = the battery gives, in = it takes; measured per direction: from the grid and the sun / to the home and the grid
                    Add(parsed.BatteryOut, Text(source, "stat_energy_from"));
                    Add(parsed.BatteryIn, Text(source, "stat_energy_to"));
                    Add(parsed.BatteryFromGrid, Text(source, "stat_energy_from_grid"));
                    Add(parsed.BatteryFromSolar, Text(source, "stat_energy_from_solar"));
                    Add(parsed.BatteryToHome, Text(source, "stat_energy_to_home"));
                    Add(parsed.BatteryToGrid, Text(source, "stat_energy_to_grid"));
                    Add(parsed.BatteryPower, Text(source, "stat_rate"));
                    Add(parsed.BatteryLevel, Text(source, "stat_soc"));
                    break;
                case "home":
                    Add(parsed.Home, Text(source, "stat_energy_to"));
                    Add(parsed.HomePower, Text(source, "stat_rate"));
                    break;
                case "gas":
                    Add(parsed.Gas, Text(source, "stat_energy_from"));
                    break;
                case "water":
                    Add(parsed.Water, Text(source, "stat_energy_from"));
                    break;
            }
        }

        foreach (var device in Items(prefs, "device_consumption"))
        {
            var energy = Text(device, "stat_consumption");
            if (energy.Length > 0 && parsed.Devices.All(known => known.Energy != energy))
            {
                parsed.Devices.Add((Text(device, "name"), energy, Text(device, "stat_rate")));
            }
        }

        return parsed;
    }

    private static async Task<EnergyPrefs> PrefsAsync(Connection connection, string token, CancellationToken cancellationToken)
    {
        if (Prefs.TryGetValue(connection.Id, out var cached) && AppClock.UtcNow - cached.When < PrefsCacheTime)
        {
            return cached.Prefs;
        }

        JsonElement answer;
        try
        {
            answer = (await HomeAssistantSocket.RunAsync(connection, token, [new JsonObject { ["type"] = "energy/get_prefs" }], cancellationToken))[0];
        }
        catch (HomeAssistantCommandException exception) when (exception.Code == "not_found")
        {
            throw new SourceException(T("Das Energie-Dashboard ist in Home Assistant noch nicht eingerichtet (Einstellungen › Dashboards › Energie).", "The energy dashboard is not set up in Home Assistant yet (Settings › Dashboards › Energy)."));
        }

        var prefs = ParsePrefs(answer);
        if (!prefs.HasGrid && !prefs.HasSolar && !prefs.HasBattery && prefs.Home.Count + prefs.HomePower.Count + prefs.Devices.Count + prefs.Gas.Count + prefs.Water.Count == 0)
        {
            throw new SourceException(T("Im Energie-Dashboard von Home Assistant ist noch nichts eingerichtet (Einstellungen › Dashboards › Energie).", "Nothing is set up in the energy dashboard of Home Assistant yet (Settings › Dashboards › Energy)."));
        }

        Prefs[connection.Id] = (prefs, AppClock.UtcNow);
        return prefs;
    }

    // ---- Now: the power sensors -------------------------------------------------------------------------------------------

    /// <summary>A sensor of the dashboard now: its state, unit and name.</summary>
    internal sealed record SensorState(string State, string Unit, string Name);

    /// <summary>The state, unit and name of the power sensors (and the battery's charge, the names of the devices) – one template call.</summary>
    private static async Task<IReadOnlyDictionary<string, SensorState>> LiveAsync(Connection connection, string token, EnergyPrefs prefs, CancellationToken cancellationToken)
    {
        var ids = prefs.PowerSensors.Concat(prefs.BatteryLevel).Concat(prefs.Devices.Select(device => device.Energy)).Concat(prefs.Gas).Concat(prefs.Water)
            .Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).Take(200).ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<string, SensorState>();
        }

        var template = "{% set ids = " + JsonSerializer.Serialize(ids) + " %}[{% for id in ids %}[{{ id | tojson }}, {{ states(id) | tojson }}, "
                       + "{{ (state_attr(id, 'unit_of_measurement') or '') | tojson }}, {{ (state_attr(id, 'friendly_name') or '') | tojson }}]"
                       + "{% if not loop.last %},{% endif %}{% endfor %}]";
        var states = new Dictionary<string, SensorState>(StringComparer.Ordinal);
        try
        {
            var answer = await HomeAssistantClient.RenderTemplateAsync(connection, token, template, cancellationToken);
            using var document = JsonDocument.Parse(answer);
            foreach (var row in document.RootElement.EnumerateArray().Where(row => row.ValueKind == JsonValueKind.Array && row.GetArrayLength() >= 4))
            {
                states[JsonPath.TextOf(row[0])] = new SensorState(JsonPath.TextOf(row[1]), JsonPath.TextOf(row[2]), JsonPath.TextOf(row[3]));
            }

            return states;
        }
        catch (Exception exception) when (exception is SourceException or JsonException or InvalidOperationException)
        {
            // the template API is for administrators only: a token of another user reads the sensors one by one
            Log.Info($"The sensors of the energy dashboard are read one by one: {exception.Message}");
        }

        var read = await Task.WhenAll(ids.Take(40).Select(async id =>
        {
            try
            {
                var state = await HomeAssistantClient.StateAsync(connection, token, id, cancellationToken);
                var attributes = state.TryGetProperty("attributes", out var found) ? found : default;
                string Attribute(string name) => attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty(name, out var value) ? JsonPath.TextOf(value) : "";
                return (Id: id, State: new SensorState(state.TryGetProperty("state", out var text) ? JsonPath.TextOf(text) : "", Attribute("unit_of_measurement"), Attribute("friendly_name")));
            }
            catch (SourceException)
            {
                return (Id: id, State: (SensorState?)null);
            }
        }));
        foreach (var (id, state) in read)
        {
            if (state is not null)
            {
                states[id] = state;
            }
        }

        return states;
    }

    /// <summary>A power in kW ("830" W → 0,83; "1.2" kW → 1,2); null: not a number (unavailable).</summary>
    internal static double? Kilowatts(SensorState? sensor)
    {
        if (sensor is null || JsonPath.PlainNumber(sensor.State) is not { } value)
        {
            return null;
        }

        return sensor.Unit.Trim() switch
        {
            "kW" => value,
            "MW" => value * 1000,
            "GW" => value * 1_000_000,
            "mW" => value / 1_000_000,
            _ => value / 1000,
        };
    }

    // ---- Today: the statistics ------------------------------------------------------------------------------------------

    /// <summary>
    /// The energy of today: the figures of the dashboard, each statistic's total (devices, gas, water), the figures of every hour and the power
    /// curve (every five minutes) – or nothing when it could not be read.
    /// </summary>
    internal sealed record TodayFigures(EnergyFigures Figures, IReadOnlyDictionary<string, double> Totals)
    {
        public IReadOnlyList<EnergyHour> Hours { get; init; } = [];

        public IReadOnlyList<EnergyPoint> Curve { get; init; } = [];

        /// <summary>Local midnight at the start and the end of the day.</summary>
        public DateTimeOffset Start { get; init; }

        public DateTimeOffset End { get; init; }
    }

    /// <summary>The energy of today – or the reason it could not be read (a failure is not kept: the next reading tries again).</summary>
    private static async Task<(TodayFigures? Today, string? Error)> TodayAsync(Connection connection, string token, EnergyPrefs prefs, CancellationToken cancellationToken)
    {
        var today = AppClock.Today;
        var day = DateOnly.FromDateTime(today);
        var cached = Todays.TryGetValue(connection.Id, out var found) && found.Day == day ? found : default;
        if (cached.Today is not null && AppClock.UtcNow - cached.When < TodayCacheTime)
        {
            return (cached.Today, null);
        }

        var energyIds = prefs.EnergyStatistics.Distinct(StringComparer.Ordinal).ToList();
        var powerIds = CurveSensors(prefs).ToList();
        if (energyIds.Count == 0 && powerIds.Count == 0)
        {
            return (null, null);
        }

        // each midnight with its own offset (the days the clocks change have 23 or 25 hours)
        var start = new DateTimeOffset(today);
        var end = new DateTimeOffset(today.AddDays(1));
        var commands = new List<JsonObject>();
        if (energyIds.Count > 0)
        {
            commands.Add(StatisticsCommand(energyIds, start, end, "hour", "change", new JsonObject { ["energy"] = "kWh", ["volume"] = "m³" }));
        }

        if (powerIds.Count > 0)
        {
            // the curve of the day: the means of the power sensors every five minutes (the short-term statistics Home Assistant keeps 10 days)
            commands.Add(StatisticsCommand(powerIds, start, end, "5minute", "mean", new JsonObject { ["power"] = "kW" }));
        }

        try
        {
            IReadOnlyList<JsonElement> answers;
            try
            {
                answers = await HomeAssistantSocket.RunAsync(connection, token, commands, cancellationToken);
            }
            catch (HomeAssistantCommandException exception) when (commands.Count > 1)
            {
                // a Home Assistant that refuses the curve still gives the energy of every hour
                Log.Warning($"The power curve of the energy dashboard could not be read: {exception.Message}");
                answers = [(await HomeAssistantSocket.RunAsync(connection, token, [commands[0]], cancellationToken))[0], default];
            }

            var figures = ParseToday(prefs, energyIds.Count > 0 ? answers[0] : default) with
            {
                Curve = powerIds.Count > 0 ? ParseCurve(prefs, answers[^1]) : [],
                Start = start,
                End = end,
            };
            Todays[connection.Id] = (figures, AppClock.UtcNow, day);
            return (figures, null);
        }
        catch (SourceException exception)
        {
            // the power of this moment still shows, and today's energy of a little earlier; the next reading tries again
            Log.Warning($"The statistics of the energy dashboard could not be read: {exception.Message}");
            return cached.Today is not null ? (cached.Today, null) : (null, exception.Message);
        }
    }

    /// <summary>The sensors of the power curve: the power of the sun, the grid, the battery and the home, and the battery's charge.</summary>
    internal static IEnumerable<string> CurveSensors(EnergyPrefs prefs) =>
        prefs.SourcePowerSensors.Concat(prefs.BatteryLevel).Where(id => id.Length > 0).Distinct(StringComparer.Ordinal);

    private static JsonObject StatisticsCommand(IEnumerable<string> ids, DateTimeOffset start, DateTimeOffset end, string period, string type, JsonObject units) => new()
    {
        ["type"] = "recorder/statistics_during_period",
        ["start_time"] = start.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
        ["end_time"] = end.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
        ["statistic_ids"] = new JsonArray(ids.Select(id => (JsonNode)JsonValue.Create(id)!).ToArray()),
        ["period"] = period,
        ["units"] = units,
        ["types"] = new JsonArray(type),
    };

    /// <summary>The start of a row of statistics: milliseconds since 1970 (today's Home Assistant) or a time as text (older versions); null: none.</summary>
    internal static DateTimeOffset? StartOf(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("start", out var start))
        {
            return null;
        }

        if (start.ValueKind == JsonValueKind.Number && start.TryGetDouble(out var milliseconds) && Math.Abs(milliseconds) < 253_402_300_799_000)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds((long)milliseconds);
        }

        if (start.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(start.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time))
        {
            return time;
        }

        return null;
    }

    /// <summary>Every row of every statistic ({id: [{start, …}, …]}) with a start and a number in <paramref name="field"/>, by its start (UTC ticks).</summary>
    private static SortedDictionary<long, Dictionary<string, double>> Rows(JsonElement statistics, string field)
    {
        var rows = new SortedDictionary<long, Dictionary<string, double>>();
        if (statistics.ValueKind != JsonValueKind.Object)
        {
            return rows;
        }

        foreach (var statistic in statistics.EnumerateObject())
        {
            if (statistic.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var row in statistic.Value.EnumerateArray())
            {
                // a row without a start, or whose value is missing or null (nothing measured), is passed over
                if (StartOf(row) is not { } start || !row.TryGetProperty(field, out var value) || JsonPath.NumberOf(value) is not { } amount || !double.IsFinite(amount))
                {
                    continue;
                }

                if (!rows.TryGetValue(start.UtcTicks, out var at))
                {
                    rows[start.UtcTicks] = at = new Dictionary<string, double>(StringComparer.Ordinal);
                }

                at[statistic.Name] = at.GetValueOrDefault(statistic.Name) + amount;
            }
        }

        return rows;
    }

    /// <summary>
    /// The statistics of today ({id: [{start, change}, …]}) as the dashboard shows them: the flows worked out per hour (kept per hour, in time order)
    /// and added up; each statistic's total besides.
    /// </summary>
    internal static TodayFigures ParseToday(EnergyPrefs prefs, JsonElement statistics)
    {
        var rows = Rows(statistics, "change");
        var totals = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (id, amount) in rows.Values.SelectMany(hour => hour))
        {
            totals[id] = totals.GetValueOrDefault(id) + amount;
        }

        var hours = rows.Select(row =>
        {
            var hour = row.Value;
            double Of(IEnumerable<string> ids) => ids.Sum(id => Math.Max(0, hour.GetValueOrDefault(id)));
            // like Home Assistant: a measured flow of the battery counts when the meter on its other end is set up
            var battery = new BatteryFlows(
                prefs.GridImport.Count > 0 ? Of(prefs.BatteryFromGrid) : 0,
                prefs.Solar.Count > 0 ? Of(prefs.BatteryFromSolar) : 0,
                Of(prefs.BatteryToHome),
                prefs.GridExport.Count > 0 ? Of(prefs.BatteryToGrid) : 0);
            var hourFigures = Split(Of(prefs.Solar), Of(prefs.GridImport), Of(prefs.GridExport), Of(prefs.BatteryOut), Of(prefs.BatteryIn), null, battery);
            // the home: measured where its meter has a value for the hour, else what came in less what went out (not cut at zero per hour)
            var measured = prefs.Home.Any(hour.ContainsKey) ? Of(prefs.Home) : (double?)null;
            var derived = hourFigures.GridImport + hourFigures.Solar + hourFigures.BatteryOut - hourFigures.GridExport - hourFigures.BatteryIn;
            return new EnergyHour(new DateTimeOffset(row.Key, TimeSpan.Zero), hourFigures with { Home = measured ?? derived });
        }).ToList();
        var figures = Sum(hours.Select(hour => hour.Figures));
        return new TodayFigures(figures with { Home = Math.Max(0, figures.Home) }, totals)
        {
            Hours = hours.Select(hour => hour with { Figures = hour.Figures with { Home = Math.Max(0, hour.Figures.Home) } }).ToList(),
        };
    }

    /// <summary>
    /// The power curve of today ({id: [{start, mean}, …]}, kW and %): every five minutes the sun (at least 0), the grid and the battery (their signs
    /// as Home Assistant has them: + draws / discharges), the home – measured, else what the sun, the grid and the battery give (never below 0) –
    /// and the battery's charge (the average of several). A sensor without a mean for a time is left out of it; a time with nothing is passed over.
    /// </summary>
    internal static IReadOnlyList<EnergyPoint> ParseCurve(EnergyPrefs prefs, JsonElement statistics)
    {
        var points = new List<EnergyPoint>();
        foreach (var (ticks, values) in Rows(statistics, "mean"))
        {
            double? Of(IEnumerable<string> ids, Func<double, double> each)
            {
                var found = ids.Where(values.ContainsKey).ToList();
                return found.Count == 0 ? null : found.Sum(id => each(values[id]));
            }

            var solar = Of(prefs.SolarPower, value => Math.Max(0, value));
            var grid = Of(prefs.GridPower, value => value);
            var battery = Of(prefs.BatteryPower, value => value);
            var measured = prefs.HomePower.Where(values.ContainsKey).Select(id => (double?)values[id]).FirstOrDefault();
            var home = measured is { } used ? Math.Max(0, used)
                : solar is null && grid is null && battery is null ? (double?)null
                : Math.Max(0, (solar ?? 0) + (grid ?? 0) + (battery ?? 0));
            var levels = prefs.BatteryLevel.Where(values.ContainsKey).Select(id => values[id]).ToList();
            if (home is null && levels.Count == 0)
            {
                continue;
            }

            points.Add(new EnergyPoint
            {
                Time = new DateTimeOffset(ticks, TimeSpan.Zero),
                Solar = solar,
                Grid = grid,
                Battery = battery,
                Home = home,
                BatteryLevel = levels.Count > 0 ? Math.Clamp(levels.Average(), 0, 100) : null,
            });
        }

        return points;
    }

    /// <summary>How much of the sun's energy was used here, in the home or the battery (0–1; null: no sun) – (solar − solar → grid) / solar.</summary>
    public static double? SelfConsumption(EnergyFigures figures) => figures.Solar > 0.0005 ? Math.Clamp(1 - figures.SolarToGrid / figures.Solar, 0, 1) : null;

    /// <summary>
    /// The key figures of today under the charts – only those that apply: Autarkie (with a grid), Eigenverbrauch and Ertrag (with the sun), Bezug and
    /// Einspeisung (with a grid); nothing without today's statistics.
    /// </summary>
    public static IReadOnlyList<ReadingDetail> TodayKpis(EnergyFlow flow)
    {
        var kpis = new List<ReadingDetail>();
        if (!flow.HasToday)
        {
            return kpis;
        }

        static string Kwh(double value) => $"{WidgetFormat.Number(value, value < 10 ? 2 : 1)} kWh";
        static string Percent(double share) => $"{WidgetFormat.Number(share * 100, 0)} %";
        var today = flow.Today;
        if (flow.HasGrid && SelfSufficiency(today) is { } sufficiency)
        {
            kpis.Add(new ReadingDetail(T("Autarkie", "Self-sufficiency"), Percent(sufficiency)));
        }

        if (flow.HasSolar && SelfConsumption(today) is { } consumption)
        {
            kpis.Add(new ReadingDetail(T("Eigenverbrauch", "Self-consumption"), Percent(consumption)));
        }

        if (flow.HasSolar)
        {
            kpis.Add(new ReadingDetail(T("Ertrag", "Solar production"), Kwh(today.Solar)));
        }

        if (flow.HasGrid)
        {
            kpis.Add(new ReadingDetail(T("Bezug", "Grid import"), Kwh(today.GridImport)));
            kpis.Add(new ReadingDetail(T("Einspeisung", "Grid export"), Kwh(today.GridExport)));
        }

        return kpis;
    }

    /// <summary>The values of a moment of the curve in words: "14:35 · Solar 3,41 kW · Haus 0,82 kW · Einspeisung 2,20 kW · Akku lädt 0,39 kW · Ladestand 76 %".</summary>
    public static string PointText(EnergyPoint point)
    {
        static string Kw(double value) => $"{WidgetFormat.Number(Math.Abs(value), 2)} kW";
        var parts = new List<string> { point.Time.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) };
        if (point.Solar is { } solar)
        {
            parts.Add($"Solar {Kw(solar)}");
        }

        if (point.Home is { } home)
        {
            parts.Add(F("Haus {0}", "Home {0}", Kw(home)));
        }

        if (point.Grid is { } grid)
        {
            parts.Add(grid < -0.0005 ? F("Einspeisung {0}", "Grid export {0}", Kw(grid)) : F("Bezug {0}", "Grid import {0}", Kw(grid)));
        }

        if (point.Battery is { } battery)
        {
            parts.Add(battery < -0.0005 ? F("Akku lädt {0}", "Battery charging {0}", Kw(battery)) : battery > 0.0005 ? F("Akku entlädt {0}", "Battery discharging {0}", Kw(battery)) : T("Akku 0,00 kW", "Battery 0.00 kW"));
        }

        if (point.BatteryLevel is { } level)
        {
            parts.Add(F("Ladestand {0} %", "Charge {0} %", WidgetFormat.Number(level, 0)));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// The energy of an hour in words: "13–14 Uhr · Verbrauch 1,10 kWh · aus Solar 0,80 kWh · aus dem Akku 0,10 kWh · aus dem Netz 0,20 kWh ·
    /// Einspeisung 1,50 kWh · in den Akku 0,30 kWh" (what is zero is left out, the use always shows).
    /// </summary>
    public static string HourText(EnergyHour hour)
    {
        static string Kwh(double value) => $"{WidgetFormat.Number(value, 2)} kWh";
        var figures = hour.Figures;
        var start = hour.Start.ToLocalTime();
        var parts = new List<string>
        {
            F("{0}–{1} Uhr", "{0}:00–{1}:00", start.ToString("HH", CultureInfo.InvariantCulture), start.AddHours(1).ToString("HH", CultureInfo.InvariantCulture)),
            F("Verbrauch {0}", "Consumption {0}", Kwh(figures.Home)),
        };
        foreach (var (name, amount) in new[]
                 {
                     (T("aus Solar", "from solar"), figures.SolarToHome), (T("aus dem Akku", "from the battery"), figures.BatteryToHome), (T("aus dem Netz", "from the grid"), figures.GridToHome),
                     (T("Einspeisung", "Grid export"), figures.GridExport), (T("in den Akku", "into the battery"), figures.BatteryIn),
                 })
        {
            if (amount > 0.0005)
            {
                parts.Add($"{name} {Kwh(amount)}");
            }
        }

        return string.Join(" · ", parts);
    }

    // ---- The widget ----------------------------------------------------------------------------------------------------

    /// <summary>The flow of the home now and today, from the dashboard, the sensors and the statistics.</summary>
    internal static EnergyFlow Flow(EnergyPrefs prefs, IReadOnlyDictionary<string, SensorState> live, TodayFigures? today)
    {
        double? Power(string id) => Kilowatts(live.GetValueOrDefault(id));
        var measured = prefs.SourcePowerSensors.Select(Power).Any(power => power is not null);
        var solar = prefs.SolarPower.Sum(id => Math.Max(0, Power(id) ?? 0));
        var grid = prefs.GridPower.Select(id => Power(id) ?? 0).ToList();
        var battery = prefs.BatteryPower.Sum(id => Power(id) ?? 0);
        var home = prefs.HomePower.Select(Power).FirstOrDefault(power => power is not null);
        var now = Split(solar, grid.Where(power => power > 0).Sum(), -grid.Where(power => power < 0).Sum(), Math.Max(0, battery), Math.Max(0, -battery), home);
        var levels = prefs.BatteryLevel.Select(id => JsonPath.PlainNumber(live.GetValueOrDefault(id)?.State ?? "")).OfType<double>().ToList();
        var totals = today?.Totals ?? new Dictionary<string, double>();
        double? Total(IReadOnlyCollection<string> ids) => today is null || ids.Count == 0 ? null : ids.Sum(id => totals.GetValueOrDefault(id));
        // the statistics come in kWh (energy) or m³ (every volume): which one by the unit of the meter
        string UnitOf(IReadOnlyCollection<string> ids) => ids.Select(id => live.GetValueOrDefault(id)?.Unit ?? "").FirstOrDefault(unit => unit.Length > 0) switch
        {
            null => "",
            "Wh" or "kWh" or "MWh" or "GWh" or "TWh" or "mWh" or "J" or "kJ" or "MJ" or "GJ" or "cal" or "kcal" or "Mcal" or "Gcal" => "kWh",
            _ => "m³",
        };
        var devices = prefs.Devices
            .Select(device => new EnergyDevice(
                device.Name.Length > 0 ? device.Name : live.GetValueOrDefault(device.Energy)?.Name is { Length: > 0 } name ? name : device.Energy,
                device.Power.Length > 0 ? Power(device.Power) : null,
                today is null ? null : totals.GetValueOrDefault(device.Energy)))
            .OrderByDescending(device => device.Power ?? -1).ThenByDescending(device => device.Today ?? -1)
            .ToList();
        // the energy of today needs its statistics (a dashboard of power sensors only has the curve)
        var hasToday = today is not null && prefs.EnergyStatistics.Any();
        return new EnergyFlow
        {
            HasGrid = prefs.HasGrid,
            HasSolar = prefs.HasSolar,
            HasBattery = prefs.HasBattery,
            HasLive = measured,
            HasToday = hasToday,
            Now = measured ? now : new EnergyFigures(),
            Today = hasToday ? today!.Figures : new EnergyFigures(),
            Day = today is null ? null : new EnergyDay { Start = today.Start, End = today.End, Curve = today.Curve, Hours = today.Hours },
            BatteryLevel = levels.Count > 0 ? Math.Round(levels.Average(), 1) : null,
            GasToday = Total(prefs.Gas),
            GasUnit = UnitOf(prefs.Gas),
            WaterToday = Total(prefs.Water),
            WaterUnit = prefs.Water.Count > 0 ? "m³" : "",
            Devices = devices,
        };
    }

    /// <summary>The values of the widget: the home, the sun, the grid and the battery – the power now (kW), without power sensors the energy of today (kWh).</summary>
    internal static IReadOnlyList<SourceValue> Values(EnergyFlow flow)
    {
        var live = flow.HasLive;
        var figures = live ? flow.Now : flow.Today;
        var unit = live ? "kW" : "kWh";
        var details = Details(flow);
        var values = new List<SourceValue>
        {
            Value(T("Haus", "Home"), figures.Home, unit, "home", WidgetColor.Accent, flow) with { Details = details, Tooltip = Tooltip(flow) },
        };
        if (flow.HasSolar)
        {
            values.Add(Value("Solar", figures.Solar, unit, "sun", WidgetColor.Amber, flow));
        }

        if (flow.HasGrid)
        {
            var net = figures.GridImport - figures.GridExport;
            values.Add(Value(T("Netz", "Grid"), net, unit, "plug", net < 0 ? WidgetColor.Violet : WidgetColor.Blue, flow));
        }

        if (flow.HasBattery)
        {
            values.Add(flow.BatteryLevel is { } level
                ? Value(T("Akku", "Battery"), level, "%", figures.BatteryIn > figures.BatteryOut ? "battery-charging" : "battery", WidgetColor.Teal, flow) with { Max = 100, DefaultDecimals = 0 }
                : Value(T("Akku", "Battery"), figures.BatteryOut - figures.BatteryIn, unit, "battery", WidgetColor.Teal, flow));
        }

        return values;
    }

    private static SourceValue Value(string label, double value, string unit, string icon, WidgetColor color, EnergyFlow flow) => new()
    {
        Label = label,
        Value = Math.Round(value, 3),
        Unit = unit,
        Icon = icon,
        Color = color,
        DefaultFormat = "{value} {unit}",
        DefaultDecimals = unit == "%" ? 0 : Math.Abs(value) < 10 ? 2 : 1,
        Energy = flow,
    };

    private static List<ReadingDetail> Details(EnergyFlow flow)
    {
        var details = new List<ReadingDetail>();
        string Kwh(double value) => $"{WidgetFormat.Number(value, value < 10 ? 2 : 1)} kWh";
        if (flow.HasToday)
        {
            details.Add(new ReadingDetail(T("Verbrauch heute", "Consumption today"), Kwh(flow.Today.Home)));
            if (flow.HasSolar)
            {
                details.Add(new ReadingDetail(T("Solar heute", "Solar today"), Kwh(flow.Today.Solar)));
            }

            if (flow.HasGrid)
            {
                details.Add(new ReadingDetail(T("Bezug heute", "Grid import today"), Kwh(flow.Today.GridImport)));
                details.Add(new ReadingDetail(T("Einspeisung heute", "Grid export today"), Kwh(flow.Today.GridExport)));
            }

            if (flow.HasBattery)
            {
                details.Add(new ReadingDetail(T("Akku geladen / entladen", "Battery charged / discharged"), $"{Kwh(flow.Today.BatteryIn)} / {Kwh(flow.Today.BatteryOut)}"));
            }

            if (SelfSufficiency(flow.Today) is { } share && flow.HasGrid)
            {
                details.Add(new ReadingDetail(T("Autarkie heute", "Self-sufficiency today"), $"{WidgetFormat.Number(share * 100, 0)} %"));
            }

            if (flow.GasToday is { } gas)
            {
                details.Add(new ReadingDetail(T("Gas heute", "Gas today"), $"{WidgetFormat.Number(gas, 2)} {flow.GasUnit}".Trim()));
            }

            if (flow.WaterToday is { } water)
            {
                details.Add(new ReadingDetail(T("Wasser heute", "Water today"), $"{WidgetFormat.Number(water, 2)} {flow.WaterUnit}".Trim()));
            }
        }

        if (!flow.HasLive)
        {
            details.Add(new ReadingDetail(T("Leistung jetzt", "Power now"), T("Im Energie-Dashboard sind keine Leistungssensoren eingetragen (ab Home Assistant 2025.12).", "No power sensors are set in the energy dashboard (Home Assistant 2025.12 and later).")));
        }

        return details;
    }

    private static string Tooltip(EnergyFlow flow)
    {
        var figures = flow.HasLive ? flow.Now : flow.Today;
        var unit = flow.HasLive ? "kW" : T("kWh heute", "kWh today");
        var parts = new List<string> { F("Haus {0} {1}", "Home {0} {1}", WidgetFormat.Number(figures.Home, 2), unit) };
        if (flow.HasSolar)
        {
            parts.Add($"Solar {WidgetFormat.Number(figures.Solar, 2)} {unit}");
        }

        if (flow.HasGrid)
        {
            parts.Add(figures.GridExport > figures.GridImport
                ? F("Einspeisung {0} {1}", "Grid export {0} {1}", WidgetFormat.Number(figures.GridExport, 2), unit)
                : F("Bezug {0} {1}", "Grid import {0} {1}", WidgetFormat.Number(figures.GridImport, 2), unit));
        }

        return string.Join(" · ", parts);
    }

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static void Add(List<string> list, string id)
    {
        if (id.Length > 0 && !list.Contains(id))
        {
            list.Add(id);
        }
    }
}
