using System.Collections.Concurrent;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Text.Json;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// Reads the values of a widget from their sources: this computer, Home Assistant, UniFi, a FRITZ!Box, a web address, a script, a ping, the clock.
/// The values of one widget are read together and share what they fetch (the states of a Home Assistant, the health of a UniFi console, the speed,
/// the line or the guest network of a FRITZ!Box, the answer of a web address, one measurement of the network). A value that fails does not take the others with it: it carries the reason. Every
/// permission is checked here (scripts: policy + trust on this computer; network sources: policy).
/// </summary>
public static class WidgetSources
{
    /// <summary>How long the entities of a room are kept before Home Assistant is asked again.</summary>
    private static readonly TimeSpan AreaCacheTime = TimeSpan.FromMinutes(10);

    private static readonly ConcurrentDictionary<string, (IReadOnlyList<string> Entities, DateTimeOffset When)> AreaCache = new();

    /// <summary>
    /// Reads every value of a widget. <paramref name="codeWrittenHere"/>: the scripts come straight from the form of this computer (the person is
    /// writing them) – then they run without the trust of a saved widget (the policy still counts).
    /// </summary>
    public static async Task<IReadOnlyList<ValueResult>> ReadAsync(Widget widget, CancellationToken cancellationToken, bool codeWrittenHere = false)
    {
        var context = new ReadContext(widget, codeWrittenHere);
        return await Task.WhenAll(widget.Values.Select(value => ReadValueAsync(context, value, cancellationToken)));
    }

    /// <summary>A time zone by its IANA or Windows id (null: unknown here).</summary>
    public static TimeZoneInfo? FindTimeZone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windows) && TryFind(windows, out var zone) ? zone
                : TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana) && TryFind(iana, out zone) ? zone : null;
        }
    }

    /// <summary>The drives a value "every drive" shows on this computer (the form offers them).</summary>
    public static IReadOnlyList<string> Drives() => SystemStats.Drives().Select(drive => drive.Name).ToList();

    /// <summary>Tests: the answer time of a host (null: no answer) instead of a real ping.</summary>
    internal static Func<string, long?>? PingForTests { get; set; }

    /// <summary>Tests: forget the rooms asked for.</summary>
    internal static void ResetForTests()
    {
        AreaCache.Clear();
        HomeAssistantEntities.ResetForTests();
        EnergyDashboard.ResetForTests();
    }

    private static async Task<ValueResult> ReadValueAsync(ReadContext context, WidgetValue value, CancellationToken cancellationToken)
    {
        try
        {
            var answers = value.Source switch
            {
                WidgetSource.System => await Task.Run(() => ReadSystem(context, value.System), cancellationToken),
                WidgetSource.HomeAssistant => await ReadHomeAssistantAsync(context, value.HomeAssistant, cancellationToken),
                WidgetSource.UniFi => [await ReadUniFiAsync(context, value.UniFi, cancellationToken)],
                WidgetSource.FritzBox => await ReadFritzBoxAsync(context, value.FritzBox, cancellationToken),
                WidgetSource.Web => [await ReadWebAsync(context, value.Web, cancellationToken)],
                WidgetSource.Script => await context.OnceAsync($"script:{value.Script.Shell}:{value.Script.Code}",
                    () => ScriptRunner.ReadAsync(context.Widget, value.Script, cancellationToken, context.CodeWrittenHere)),
                WidgetSource.Ping => [await ReadPingAsync(value.Ping, cancellationToken)],
                _ => [ReadClock(value.Clock)],
            };
            return new ValueResult(value, answers);
        }
        catch (Exception exception) when (exception is SourceException or UnavailableException or BusinessException)
        {
            return new ValueResult(value, [], exception.Message);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception
                                              or FormatException or JsonException or KeyNotFoundException)
        {
            Log.Warning($"Widget {context.Widget.Id}: a value failed: {exception.GetType().Name}: {exception.Message}");
            return new ValueResult(value, [], exception.Message);
        }
    }

    private static bool TryFind(string id, out TimeZoneInfo? zone)
    {
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            zone = null;
            return false;
        }
    }

    // ---- This computer -------------------------------------------------------------------------------------------------

    private static IReadOnlyList<SourceValue> ReadSystem(ReadContext context, SystemSourceOptions options)
    {
        switch (options.Metric)
        {
            case SystemMetric.CpuLoad:
                var load = SystemStats.CpuLoad();
                return
                [
                    new SourceValue
                    {
                        Value = load, Unit = "%", Max = 100, Icon = "cpu", DefaultFormat = "{value} {unit}",
                        Details = [new("Prozessor", $"{WidgetFormat.Number(load, 1)} %"), new("Kerne", Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture))],
                    },
                ];
            case SystemMetric.CpuTemperature:
                var temperature = SystemStats.CpuTemperature();
                return [new SourceValue { Value = temperature, Unit = "°C", Min = 20, Max = 100, Icon = "thermometer", DefaultFormat = "{value}{unit}", Details = [new("Temperatur", $"{WidgetFormat.Number(temperature, 1)} °C")] }];
            case SystemMetric.Memory:
                var memory = SystemStats.Memory();
                return
                [
                    new SourceValue
                    {
                        Value = memory.Percent, Unit = "%", Max = 100, Icon = "memory", DefaultFormat = "{value} {unit}",
                        Details = [new("Belegt", WidgetFormat.Bytes(memory.Used)), new("Frei", WidgetFormat.Bytes(memory.Total - memory.Used)), new("Gesamt", WidgetFormat.Bytes(memory.Total))],
                    },
                ];
            case SystemMetric.Network or SystemMetric.NetworkUp:
                var network = SystemStats.Network(options.Target);
                var down = network.ReceivedPerSecond * 8 / 1_000_000;
                var up = network.SentPerSecond * 8 / 1_000_000;
                var isUp = options.Metric == SystemMetric.NetworkUp;
                return
                [
                    new SourceValue
                    {
                        Value = isUp ? up : down, Unit = "Mbit/s", Icon = isUp ? "arrow-up" : "arrow-down", DefaultDecimals = 1, DefaultFormat = "{value} {unit}",
                        Details = [new("Download", $"{WidgetFormat.Number(down, 1)} Mbit/s"), new("Upload", $"{WidgetFormat.Number(up, 1)} Mbit/s"), new("Adapter", network.Adapter)],
                    },
                ];
            case SystemMetric.Disk or SystemMetric.DiskFree:
                var disks = options.Target == "*" ? SystemStats.Drives() : [SystemStats.Disk(options.Target)];
                if (disks.Count == 0)
                {
                    throw new UnavailableException("Auf diesem Computer ist kein Laufwerk bereit.");
                }

                return disks.Select(disk => Disk(disk, options.Metric == SystemMetric.DiskFree, options.Target == "*")).ToList();
            case SystemMetric.Battery:
                var battery = SystemStats.Battery() ?? throw new UnavailableException("Dieser Computer hat keinen Akku.");
                var state = battery.Charging ? "lädt" : battery.OnPower ? "am Netz" : "Akku";
                var details = new List<ReadingDetail> { new("Ladung", $"{WidgetFormat.Number(battery.Percent, 0)} %"), new("Zustand", state) };
                if (battery.Remaining is { } remaining)
                {
                    details.Add(new ReadingDetail(battery.Charging ? "Voll in" : "Restzeit", WidgetFormat.Duration(remaining)));
                }

                return
                [
                    new SourceValue
                    {
                        Value = battery.Percent, Unit = "%", Max = 100, Text = state, Icon = "battery", StateIcon = battery.Charging ? "battery-charging" : "",
                        DefaultFormat = "{value} {unit}", Details = details,
                    },
                ];
            default:
                var uptime = SystemStats.Uptime();
                return
                [
                    new SourceValue
                    {
                        Value = uptime.TotalHours, Text = WidgetFormat.Duration(uptime), Unit = "h", Icon = "clock", DefaultFormat = "{text}",
                        Details = [new("Läuft seit", WidgetFormat.Duration(uptime)), new("Gestartet", (AppClock.Now - uptime).ToString("dd.MM.yyyy HH:mm", WidgetFormat.German))],
                    },
                ];
        }
    }

    /// <summary>A drive as a value: how full (%) or how much is free (GB); named when it is one of several.</summary>
    private static SourceValue Disk(DiskState disk, bool free, bool named)
    {
        var gigabytes = 1024.0 * 1024 * 1024;
        return new SourceValue
        {
            Label = named ? DriveLabel(disk.Name) : "",
            Value = free ? disk.Free / gigabytes : disk.UsedPercent,
            Unit = free ? "GB" : "%",
            Max = free ? disk.Total / gigabytes : 100,
            Icon = "hard-drive",
            DefaultFormat = "{value} {unit}",
            DefaultDecimals = free && disk.Free / gigabytes < 100 ? 1 : 0,
            Details = [new("Laufwerk", disk.Name), new("Belegt", WidgetFormat.Bytes(disk.Used)), new("Frei", WidgetFormat.Bytes(disk.Free)), new("Gesamt", WidgetFormat.Bytes(disk.Total))],
        };
    }

    /// <summary>"C:\" → "C:", "/" → "System", "/Volumes/Daten" → "Daten".</summary>
    private static string DriveLabel(string name) => name switch
    {
        "/" => "System",
        _ when name.StartsWith("/Volumes/", StringComparison.Ordinal) => name["/Volumes/".Length..].TrimEnd('/'),
        _ => name.TrimEnd('\\', '/'),
    };

    // ---- Home Assistant ------------------------------------------------------------------------------------------------

    private static async Task<IReadOnlyList<SourceValue>> ReadHomeAssistantAsync(ReadContext context, HomeAssistantSourceOptions options, CancellationToken cancellationToken)
    {
        var connection = ConnectionService.Get(options.ConnectionId) ?? throw new SourceException("Die Datenquelle gibt es nicht mehr.");
        var token = ConnectionService.SecretOf(connection.Id);
        switch (options.Mode)
        {
            case HomeAssistantMode.Count:
                var states = await AllStatesAsync(context, connection, token, cancellationToken);
                var prefix = options.Domain + ".";
                var inDomain = states.EnumerateArray().Where(state => EntityIdOf(state).StartsWith(prefix, StringComparison.Ordinal)).ToList();
                var counted = inDomain.Where(state => string.Equals(StateOf(state), options.CountedState, StringComparison.OrdinalIgnoreCase)).ToList();
                return
                [
                    new SourceValue
                    {
                        Value = counted.Count, Max = inDomain.Count, Icon = "home", DefaultFormat = "{value} von " + inDomain.Count,
                        Details = counted.Take(12).Select(state => new ReadingDetail(FriendlyName(state), StateWord(options.CountedState))).ToList(),
                        Entities = inDomain.Take(40).Select(state => HomeAssistantEntities.StateOf(connection.Id, state)).ToList(),
                        Tooltip = counted.Count == 0 ? $"Keine {options.Domain} im Zustand „{options.CountedState}“" : string.Join(", ", counted.Take(8).Select(FriendlyName)),
                    },
                ];
            case HomeAssistantMode.Sum:
                double sum = 0;
                var unit = "";
                var sumDetails = new List<ReadingDetail>();
                var entities = new List<EntityState>();
                foreach (var entity in options.Entities)
                {
                    var state = await EntityAsync(context, connection, token, entity, cancellationToken);
                    if (WidgetFormat.ParseNumber(StateOf(state)) is { } value)
                    {
                        sum += value;
                    }

                    unit = unit.Length > 0 ? unit : UnitOf(state);
                    sumDetails.Add(new ReadingDetail(FriendlyName(state), $"{StateOf(state)} {UnitOf(state)}".Trim()));
                    entities.Add(HomeAssistantEntities.StateOf(connection.Id, state));
                }

                return [new SourceValue { Value = sum, Unit = unit, Icon = "zap", DefaultFormat = "{value} {unit}", DefaultDecimals = Math.Abs(sum) < 10 ? 2 : 0, Details = sumDetails, Entities = entities }];
            case HomeAssistantMode.Area:
                return [await ReadAreaAsync(context, connection, token, options.Area, cancellationToken)];
            case HomeAssistantMode.Energy:
                return await context.OnceAsync($"energy:{connection.Id:N}", () => EnergyDashboard.ReadAsync(connection, token, cancellationToken));
            default:
                var entityState = await EntityAsync(context, connection, token, options.Entities[0], cancellationToken);
                return [EntityValue(connection.Id, entityState, options.Attribute)];
        }
    }

    /// <summary>The value of one entity: a number with its unit, a state in German, a thermostat's temperature, a light's brightness.</summary>
    private static SourceValue EntityValue(Guid connectionId, JsonElement state, string attribute)
    {
        var entity = HomeAssistantEntities.StateOf(connectionId, state);
        var details = new List<ReadingDetail> { new("Entität", entity.Name), new("Zustand", $"{StateWord(entity.State)} {entity.Unit}".Trim()), new("Geändert", entity.Changed) };
        if (attribute.Length > 0)
        {
            var raw = state.TryGetProperty("attributes", out var attributes) && attributes.TryGetProperty(attribute, out var found) ? JsonPath.TextOf(found) : "–";
            var number = JsonPath.PlainNumber(raw);
            return new SourceValue
            {
                Value = number, Text = raw, Unit = attribute.Contains("temperature", StringComparison.Ordinal) ? "°C" : "", Icon = HomeAssistantEntities.IconOf(entity.EntityId),
                DefaultFormat = number is null ? "{text}" : "{value} {unit}", DefaultDecimals = raw.Contains('.') ? 1 : 0, Details = details, Entities = [entity],
            };
        }

        if (!entity.IsAvailable)
        {
            return new SourceValue { Text = "nicht verfügbar", Status = WidgetStatus.Warning, Icon = HomeAssistantEntities.IconOf(entity.EntityId), DefaultFormat = "{text}", Details = details, Entities = [entity] };
        }

        switch (entity.Domain)
        {
            case "climate":
                var current = entity.CurrentTemperature ?? entity.TargetTemperature;
                details.Add(new ReadingDetail("Soll", entity.TargetTemperature is { } target ? $"{WidgetFormat.Number(target, 1)} °C" : "–"));
                return new SourceValue
                {
                    Value = current, Text = StateWord(entity.State), Unit = "°C", Min = entity.MinTemperature, Max = entity.MaxTemperature, Icon = "thermometer",
                    DefaultFormat = current is null ? "{text}" : "{value} {unit}", DefaultDecimals = 1, Details = details, Entities = [entity],
                };
            case "light":
                var brightness = entity.IsOn ? entity.Brightness ?? 100 : 0;
                return new SourceValue
                {
                    Value = brightness, Text = entity.IsOn && entity.CanDim && entity.Brightness is { } level ? $"an · {WidgetFormat.Number(level, 0)} %" : StateWord(entity.State),
                    Unit = "%", Max = 100, Icon = "lightbulb", DefaultFormat = "{text}", Details = details, Entities = [entity],
                };
            case "switch" or "input_boolean" or "fan" or "automation" or "binary_sensor" or "lock" or "siren":
                return new SourceValue { Value = entity.IsOn ? 1 : 0, Max = 1, Text = StateWord(entity.State), Icon = HomeAssistantEntities.IconOf(entity.EntityId), DefaultFormat = "{text}", Details = details, Entities = [entity] };
            case "cover":
                return new SourceValue { Value = entity.Position, Unit = "%", Max = 100, Text = StateWord(entity.State), Icon = "home", DefaultFormat = "{text}", Details = details, Entities = [entity] };
        }

        var plain = JsonPath.PlainNumber(entity.State);
        var isNumber = plain is not null;
        return new SourceValue
        {
            Value = plain,
            Text = StateWord(entity.State),
            Unit = entity.Unit,
            Max = entity.Unit == "%" ? 100 : null,
            Icon = HomeAssistantEntities.IconOf(entity.EntityId),
            DefaultFormat = isNumber ? "{value} {unit}" : "{text}",
            DefaultDecimals = isNumber && entity.State.Contains('.') ? 1 : 0,
            Details = details,
            Entities = [entity],
        };
    }

    /// <summary>A room: its temperature (and humidity), how many lights are on – every entity of it for the window.</summary>
    private static async Task<SourceValue> ReadAreaAsync(ReadContext context, Connection connection, string token, string area, CancellationToken cancellationToken)
    {
        var key = $"{connection.Id:N}:{area}";
        IReadOnlyList<string> ids;
        if (AreaCache.TryGetValue(key, out var cached) && AppClock.UtcNow - cached.When < AreaCacheTime)
        {
            ids = cached.Entities;
        }
        else
        {
            var answer = await HomeAssistantClient.RenderTemplateAsync(connection, token, $"{{{{ area_entities({JsonSerializer.Serialize(area)}) | tojson }}}}", cancellationToken);
            ids = ParseList(answer);
            AreaCache[key] = (ids, AppClock.UtcNow);
        }

        if (ids.Count == 0)
        {
            throw new SourceException($"Den Raum „{area}“ gibt es in Home Assistant nicht – oder ihm ist nichts zugeordnet.");
        }

        var wanted = ids.ToHashSet(StringComparer.Ordinal);
        var states = await AllStatesAsync(context, connection, token, cancellationToken);
        var members = states.EnumerateArray().Where(state => wanted.Contains(EntityIdOf(state))).ToList();
        var entities = members.Select(state => HomeAssistantEntities.StateOf(connection.Id, state))
            .OrderBy(entity => HomeAssistantEntities.Order(entity.Domain)).ThenBy(entity => entity.Name, StringComparer.CurrentCultureIgnoreCase).Take(40).ToList();
        double? Measured(string deviceClass) => members
            .Where(state => DeviceClassOf(state) == deviceClass)
            .Select(state => JsonPath.PlainNumber(StateOf(state))).FirstOrDefault(number => number is not null);
        var temperature = Measured("temperature") ?? entities.FirstOrDefault(entity => entity.Domain == "climate" && entity.CurrentTemperature is not null)?.CurrentTemperature;
        var humidity = Measured("humidity");
        var lights = entities.Where(entity => entity.Domain == "light").ToList();
        var lightsOn = lights.Count(entity => entity.IsOn);
        var parts = new List<string>();
        if (temperature is { } celsius)
        {
            parts.Add($"{WidgetFormat.Number(celsius, 1)} °C");
        }

        if (lights.Count > 0)
        {
            parts.Add(lightsOn == 0 ? "Licht aus" : lightsOn == 1 ? "1 Licht an" : $"{lightsOn} Lichter an");
        }

        var details = new List<ReadingDetail> { new("Raum", area) };
        if (temperature is { } shown)
        {
            details.Add(new ReadingDetail("Temperatur", $"{WidgetFormat.Number(shown, 1)} °C"));
        }

        if (humidity is { } moisture)
        {
            details.Add(new ReadingDetail("Luftfeuchte", $"{WidgetFormat.Number(moisture, 0)} %"));
        }

        if (lights.Count > 0)
        {
            details.Add(new ReadingDetail("Lichter an", $"{lightsOn} von {lights.Count}"));
        }

        return new SourceValue
        {
            Value = temperature ?? lightsOn,
            Unit = temperature is null ? "" : "°C",
            Text = parts.Count > 0 ? string.Join(" · ", parts) : $"{entities.Count} Geräte",
            Icon = "home",
            DefaultFormat = "{text}",
            DefaultDecimals = 1,
            Details = details,
            Entities = entities,
        };
    }

    private static Task<JsonElement> AllStatesAsync(ReadContext context, Connection connection, string token, CancellationToken cancellationToken) =>
        context.OnceAsync($"ha-states:{connection.Id:N}", () => HomeAssistantClient.StatesAsync(connection, token, cancellationToken));

    private static Task<JsonElement> EntityAsync(ReadContext context, Connection connection, string token, string entity, CancellationToken cancellationToken) =>
        context.OnceAsync($"ha:{connection.Id:N}:{entity}", () => HomeAssistantClient.StateAsync(connection, token, entity, cancellationToken));

    /// <summary>A JSON list of texts (the answer of a template); empty when it is none.</summary>
    internal static IReadOnlyList<string> ParseList(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json.Trim().Length > 0 ? json : "[]");
            return document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().Select(JsonPath.TextOf).Where(text => text.Length > 0).ToList()
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string EntityIdOf(JsonElement state) => state.TryGetProperty("entity_id", out var id) ? id.GetString() ?? "" : "";

    private static string StateOf(JsonElement state) => state.TryGetProperty("state", out var value) ? value.GetString() ?? "" : "";

    private static string DeviceClassOf(JsonElement state) =>
        state.TryGetProperty("attributes", out var attributes) && attributes.TryGetProperty("device_class", out var value) ? value.GetString() ?? "" : "";

    private static string FriendlyName(JsonElement state) => HomeAssistantEntities.NameOf(state);

    private static string UnitOf(JsonElement state) =>
        state.TryGetProperty("attributes", out var attributes) && attributes.TryGetProperty("unit_of_measurement", out var unit) ? unit.GetString() ?? "" : "";

    /// <summary>The German word of a state of Home Assistant (on → an).</summary>
    internal static string StateWord(string state) => state switch
    {
        "on" => "an",
        "off" => "aus",
        "open" => "offen",
        "opening" => "öffnet",
        "closed" => "zu",
        "closing" => "schließt",
        "locked" => "abgeschlossen",
        "unlocked" => "offen",
        "home" => "zu Hause",
        "not_home" => "unterwegs",
        "playing" => "spielt",
        "paused" => "pausiert",
        "idle" => "bereit",
        "heat" => "heizt",
        "cool" => "kühlt",
        "heat_cool" => "heizt / kühlt",
        "auto" => "automatisch",
        "dry" => "entfeuchtet",
        "fan_only" => "lüftet",
        "unavailable" or "unknown" => "nicht verfügbar",
        _ => state,
    };

    // ---- UniFi ---------------------------------------------------------------------------------------------------------

    private static async Task<SourceValue> ReadUniFiAsync(ReadContext context, UniFiSourceOptions options, CancellationToken cancellationToken)
    {
        var connection = ConnectionService.Get(options.ConnectionId) ?? throw new SourceException("Die Datenquelle gibt es nicht mehr.");
        var health = await context.OnceAsync($"unifi:{connection.Id:N}", () => UniFiClient.HealthAsync(connection, ConnectionService.SecretOf(connection.Id), cancellationToken));
        health.TryGetValue("wan", out var wan);
        health.TryGetValue("www", out var www);
        var details = new List<ReadingDetail>();
        var wanStatus = Text(wan, "status");
        var latency = Number(www, "latency");
        var uptime = Number(www, "uptime") ?? (wan.ValueKind == JsonValueKind.Object && wan.TryGetProperty("gw_system-stats", out var stats) ? Number(stats, "uptime") : null);
        var address = Text(wan, "wan_ip");
        var status = wanStatus is null or "ok" ? (WidgetStatus?)null : WidgetStatus.Critical;
        if (wanStatus is not null)
        {
            details.Add(new ReadingDetail("WAN", wanStatus == "ok" ? "verbunden" : wanStatus));
        }

        if (address is not null)
        {
            details.Add(new ReadingDetail("IP", address));
        }

        if (latency is { } ms)
        {
            details.Add(new ReadingDetail("Latenz", $"{WidgetFormat.Number(ms, 0)} ms"));
        }

        if (uptime is { } seconds)
        {
            details.Add(new ReadingDetail("Uptime", WidgetFormat.Duration(TimeSpan.FromSeconds(seconds))));
        }

        switch (options.Metric)
        {
            case UniFiMetric.Clients:
                health.TryGetValue("wlan", out var wlan);
                health.TryGetValue("lan", out var lan);
                var wireless = (Number(wlan, "num_user") ?? 0) + (Number(wlan, "num_guest") ?? 0);
                var wired = (Number(lan, "num_user") ?? 0) + (Number(lan, "num_guest") ?? 0);
                return new SourceValue
                {
                    Value = wireless + wired, Icon = "users", DefaultFormat = "{value} Geräte",
                    Details = [new("WLAN", WidgetFormat.Number(wireless, 0)), new("Kabel", WidgetFormat.Number(wired, 0)), .. details],
                };
            case UniFiMetric.WanStatus:
                return new SourceValue
                {
                    Value = latency, Unit = "ms", Text = wanStatus == "ok" ? "online" : wanStatus ?? "unbekannt", Status = status, Icon = "globe",
                    DefaultFormat = latency is null ? "{text}" : "{text} · {value} {unit}", Details = details,
                };
            default:
                var down = (Number(wan, "rx_bytes-r") ?? 0) * 8 / 1_000_000;
                var up = (Number(wan, "tx_bytes-r") ?? 0) * 8 / 1_000_000;
                var isUp = options.Metric == UniFiMetric.WanUpload;
                return new SourceValue
                {
                    Value = isUp ? up : down, Unit = "Mbit/s", Icon = isUp ? "arrow-up" : "arrow-down", Status = status, DefaultDecimals = 1, DefaultFormat = "{value} {unit}",
                    Details = [new("Download", $"{WidgetFormat.Number(down, 1)} Mbit/s"), new("Upload", $"{WidgetFormat.Number(up, 1)} Mbit/s"), .. details],
                };
        }
    }

    private static double? Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? JsonPath.NumberOf(value) : null;

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // ---- FRITZ!Box -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// A value of a FRITZ!Box. What the values of one widget ask is fetched once (download and upload share one speed, every value of the line one
    /// answer): the speed by the UPnP status or the online monitor, the line, the internet connection, the host list, the guest network.
    /// </summary>
    private static async Task<IReadOnlyList<SourceValue>> ReadFritzBoxAsync(ReadContext context, FritzBoxSourceOptions options, CancellationToken cancellationToken)
    {
        var connection = ConnectionService.Get(options.ConnectionId) ?? throw new SourceException("Die Datenquelle gibt es nicht mehr.");
        var password = ConnectionService.SecretOf(connection.Id);
        Task<T> Once<T>(string part, Func<Task<T>> fetch) where T : notnull => context.OnceAsync($"fritz:{connection.Id:N}:{part}", fetch);
        const double Mega = 1_000_000;
        switch (options.Metric)
        {
            case FritzBoxMetric.Line:
                var line = await Once("line", () => FritzBoxClient.LineAsync(connection, password, cancellationToken));
                var lineDown = line.DownBits / Mega;
                var lineUp = line.UpBits / Mega;
                var lineStatus = line.PhysicalStatus is "" or "Up" ? (WidgetStatus?)null : WidgetStatus.Critical;
                List<ReadingDetail> lineDetails = [new("Leitung", $"{WidgetFormat.Number(lineDown, 1)} / {WidgetFormat.Number(lineUp, 1)} Mbit/s"), new("Zustand", LinkWord(line.PhysicalStatus))];
                return
                [
                    new SourceValue { Label = "Upload", Value = lineUp, Unit = "Mbit/s", DefaultIcon = "arrow-up", DefaultColor = WidgetColor.Blue, Status = lineStatus, DefaultDecimals = 1, Icon = "activity", Details = lineDetails },
                    new SourceValue { Label = "Download", Value = lineDown, Unit = "Mbit/s", DefaultIcon = "arrow-down", DefaultColor = WidgetColor.Green, Status = lineStatus, DefaultDecimals = 1, Icon = "activity", Details = lineDetails },
                ];
            case FritzBoxMetric.InternetStatus:
                var internet = await Once("internet", () => FritzBoxClient.InternetAsync(connection, password, cancellationToken));
                var internetDetails = new List<ReadingDetail> { new("Verbindung", internet.IsOnline ? "verbunden" : ConnectionWord(internet.Status)) };
                if (internet.IsOnline && internet.UptimeSeconds is { } uptime)
                {
                    internetDetails.Add(new ReadingDetail("Online seit", WidgetFormat.Duration(TimeSpan.FromSeconds(uptime))));
                }

                if (internet.ExternalIp.Length > 0)
                {
                    internetDetails.Add(new ReadingDetail("IP extern", internet.ExternalIp));
                }

                return
                [
                    new SourceValue
                    {
                        Value = internet.IsOnline ? 1 : 0, Max = 1, Text = internet.IsOnline ? "online" : "offline", Status = internet.IsOnline ? null : WidgetStatus.Critical,
                        Icon = "globe", DefaultFormat = "{text}", Details = internetDetails,
                        Tooltip = $"{connection.Name}: {string.Join(" · ", internetDetails.Select(detail => $"{detail.Label} {detail.Value}"))}",
                    },
                ];
            case FritzBoxMetric.Devices:
                var hosts = await Once("hosts", () => FritzBoxClient.HostsAsync(connection, password, cancellationToken));
                return
                [
                    new SourceValue
                    {
                        Value = hosts.Active, Icon = "users", DefaultFormat = "{value} Geräte",
                        Details = [new("WLAN", hosts.Wireless.ToString(CultureInfo.InvariantCulture)), new("LAN", hosts.Wired.ToString(CultureInfo.InvariantCulture)), new("Bekannt", hosts.Known.ToString(CultureInfo.InvariantCulture))],
                        Tooltip = hosts.Names.Count == 0 ? "" : $"{connection.Name}: {string.Join(", ", hosts.Names.Take(12))}{(hosts.Names.Count > 12 ? " …" : "")}",
                    },
                ];
            case FritzBoxMetric.GuestWifi:
                var guest = await Once("guest", () => FritzBoxClient.GuestAsync(connection, password, cancellationToken));
                var state = guest.Enabled ? "on" : "off";
                return
                [
                    new SourceValue
                    {
                        Value = guest.Enabled ? 1 : 0, Max = 1, Text = StateWord(state), Icon = "wifi", DefaultFormat = "{text}",
                        Details = [new("Gästenetz", guest.Ssid.Length > 0 ? guest.Ssid : "–"), new("Zustand", StateWord(state))],
                        Entities = [new EntityState { ConnectionId = connection.Id, EntityId = EntityState.FritzBoxGuestId, Name = guest.Ssid.Length > 0 ? $"Gästenetz „{guest.Ssid}“" : "Gästenetz", State = state }],
                    },
                ];
        }

        var speed = await Once("speed", () => FritzBoxClient.SpeedAsync(connection, password, cancellationToken));
        var down = speed.DownBytes * 8 / Mega;
        var up = speed.UpBytes * 8 / Mega;
        var maxDown = speed.LineDownBits / Mega;
        var maxUp = speed.LineUpBits / Mega;
        var details = new List<ReadingDetail> { new("Download", $"{WidgetFormat.Number(down, 1)} Mbit/s"), new("Upload", $"{WidgetFormat.Number(up, 1)} Mbit/s") };
        if (maxDown is { } lineDownMax && maxUp is { } lineUpMax)
        {
            details.Add(new ReadingDetail("Leitung", $"{WidgetFormat.Number(lineDownMax, 1)} / {WidgetFormat.Number(lineUpMax, 1)} Mbit/s"));
        }

        details.Add(new ReadingDetail("Gelesen über", speed.ViaMonitor ? "Online-Monitor (TR-064)" : "UPnP-Status"));
        SourceValue Rate(string label, double value, double? max, bool isUp) => new()
        {
            Label = label, Value = value, Unit = "Mbit/s", Max = max is > 0 ? max : null, Icon = isUp ? "arrow-up" : "arrow-down", DefaultIcon = isUp ? "arrow-up" : "arrow-down",
            DefaultColor = isUp ? WidgetColor.Blue : WidgetColor.Green, DefaultDecimals = 1, Details = details,
        };
        return options.Metric switch
        {
            FritzBoxMetric.Download => [Rate("", down, maxDown, isUp: false)],
            FritzBoxMetric.Upload => [Rate("", up, maxUp, isUp: true)],
            _ => [Rate("Upload", up, maxUp, isUp: true), Rate("Download", down, maxDown, isUp: false)],
        };
    }

    /// <summary>The physical state of the line in German ("Up" → verbunden).</summary>
    private static string LinkWord(string status) => status switch
    {
        "Up" => "verbunden",
        "Down" => "getrennt",
        "Initializing" => "startet",
        "Unavailable" => "nicht verfügbar",
        "" => "–",
        _ => status,
    };

    /// <summary>The state of the internet connection in German.</summary>
    private static string ConnectionWord(string status) => status switch
    {
        "Connected" => "verbunden",
        "Connecting" => "verbindet",
        "Disconnected" => "getrennt",
        "PendingDisconnect" or "Disconnecting" => "trennt",
        "Unconfigured" => "nicht eingerichtet",
        "" => "unbekannt",
        _ => status,
    };

    // ---- Web -----------------------------------------------------------------------------------------------------------

    private static async Task<SourceValue> ReadWebAsync(ReadContext context, WebSourceOptions options, CancellationToken cancellationToken)
    {
        string url, headerName, secret;
        var allowInvalid = false;
        var name = context.Widget.Name;
        if (options.ConnectionId != Guid.Empty)
        {
            var connection = ConnectionService.Get(options.ConnectionId) ?? throw new SourceException("Die Datenquelle gibt es nicht mehr.");
            url = options.Url.Length == 0 ? connection.Url : options.Url.StartsWith('/') ? connection.Url + options.Url : options.Url;
            headerName = connection.HeaderName;
            secret = ConnectionService.SecretOf(connection.Id);
            allowInvalid = connection.AllowInvalidCertificate;
            name = connection.Name;
        }
        else
        {
            url = options.Url;
            headerName = options.HeaderName;
            secret = headerName.Length > 0 ? WidgetService.WebSecretOf(context.Widget.Id) : "";
        }

        var (body, _) = await context.OnceAsync($"web:{url}\n{headerName}", () => WebClient.GetAsync(url, headerName, secret, allowInvalid, name, cancellationToken));
        if (options.JsonPath.Length == 0)
        {
            var text = body.Trim().Split('\n').FirstOrDefault(line => line.Trim().Length > 0)?.Trim() ?? "";
            text = text.Length > 80 ? text[..80] + "…" : text;
            var number = WidgetFormat.ParseNumber(text);
            return new SourceValue { Value = number, Text = text, Icon = "globe", DefaultFormat = number is null || text.Length > 12 ? "{text}" : "{value}", DefaultDecimals = 1 };
        }

        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(body);
            root = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new SourceException("Die Antwort ist kein JSON – ohne Pfad zeigt der Wert den Text.");
        }

        var found = JsonPath.Select(root, options.JsonPath) ?? throw new SourceException($"„{options.JsonPath}“ steht nicht in der Antwort.");
        var foundNumber = JsonPath.NumberOf(found);
        var foundText = JsonPath.TextOf(found);
        var isNumber = found.ValueKind is JsonValueKind.Number || foundNumber is not null && found.ValueKind == JsonValueKind.String && JsonPath.IsNumber(foundText);
        return new SourceValue
        {
            Value = isNumber ? foundNumber : null,
            Text = foundText.Length > 80 ? foundText[..80] + "…" : foundText,
            Icon = "globe",
            DefaultFormat = isNumber ? "{value}" : "{text}",
            DefaultDecimals = foundNumber is { } value && Math.Abs(value % 1) > 0.0001 ? 1 : 0,
            Details = [new(options.JsonPath, foundText)],
        };
    }

    // ---- Ping and clock ------------------------------------------------------------------------------------------------

    private static async Task<SourceValue> ReadPingAsync(PingSourceOptions options, CancellationToken cancellationToken)
    {
        AccessPolicy.EnsureNetworkAllowed();
        if (PingForTests is { } fake)
        {
            return Ping(fake(options.Host), options.Host);
        }

        using var ping = new Ping();
        try
        {
            var reply = await ping.SendPingAsync(options.Host, TimeSpan.FromSeconds(3), cancellationToken: cancellationToken);
            return Ping(reply.Status == IPStatus.Success ? reply.RoundtripTime : null, options.Host);
        }
        catch (PingException exception)
        {
            throw new SourceException($"{options.Host} ist nicht erreichbar ({exception.InnerException?.Message ?? exception.Message}).");
        }
    }

    private static SourceValue Ping(long? milliseconds, string host) => milliseconds is { } ms
        ? new SourceValue { Value = ms, Unit = "ms", Icon = "activity", DefaultFormat = "{value} {unit}", Details = [new("Ziel", host), new("Antwortzeit", $"{ms} ms")] }
        : new SourceValue { Text = "keine Antwort", Status = WidgetStatus.Critical, Icon = "activity", DefaultFormat = "{text}", Details = [new("Ziel", host)] };

    private static SourceValue ReadClock(ClockSourceOptions options)
    {
        var zone = options.TimeZone.Length > 0 ? FindTimeZone(options.TimeZone) ?? TimeZoneInfo.Local : TimeZoneInfo.Local;
        var now = TimeZoneInfo.ConvertTime(AppClock.Now, zone);
        return new SourceValue
        {
            Text = now.ToString(options.Format, WidgetFormat.German),
            Icon = "clock",
            DefaultFormat = "{text}",
            Details = [new("Zeitzone", zone.DisplayName), new("Datum", now.ToString("dddd, d. MMMM yyyy", WidgetFormat.German)), new("Kalenderwoche", ISOWeek.GetWeekOfYear(now.DateTime).ToString(CultureInfo.InvariantCulture))],
        };
    }

    /// <summary>What the values of one reading share: each thing is fetched once.</summary>
    private sealed class ReadContext(Widget widget, bool codeWrittenHere)
    {
        private readonly ConcurrentDictionary<string, Lazy<Task<object>>> _once = new();

        public Widget Widget => widget;

        public bool CodeWrittenHere => codeWrittenHere;

        public async Task<T> OnceAsync<T>(string key, Func<Task<T>> fetch) where T : notnull =>
            (T)await _once.GetOrAdd(key, _ => new Lazy<Task<object>>(async () => await fetch())).Value;
    }
}
