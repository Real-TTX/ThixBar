using System.Globalization;
using System.Net.NetworkInformation;
using System.Text.Json;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// Reads the value of a widget from its source: this computer, Home Assistant, UniFi, a web address, a script, a ping, the clock. Every
/// permission is checked here (scripts: policy + trust on this computer; network sources: policy). A failure is a SourceException with
/// the reason in words.
/// </summary>
public static class WidgetSources
{
    /// <summary>
    /// Reads the source of a widget. <paramref name="codeWrittenHere"/>: the script comes straight from the form of this computer (the person is
    /// writing it) – then it runs without the trust of a saved widget (the policy still counts).
    /// </summary>
    public static async Task<SourceValue> ReadAsync(Widget widget, CancellationToken cancellationToken, bool codeWrittenHere = false)
    {
        try
        {
            return widget.Source switch
            {
                WidgetSource.System => await Task.Run(() => ReadSystem(widget.System), cancellationToken),
                WidgetSource.HomeAssistant => await ReadHomeAssistantAsync(widget.HomeAssistant, cancellationToken),
                WidgetSource.UniFi => await ReadUniFiAsync(widget.UniFi, cancellationToken),
                WidgetSource.Web => await ReadWebAsync(widget, cancellationToken),
                WidgetSource.Script => await ScriptRunner.ReadAsync(widget, cancellationToken, codeWrittenHere),
                WidgetSource.Ping => await ReadPingAsync(widget.Ping, cancellationToken),
                _ => ReadClock(widget.Clock),
            };
        }
        catch (UnavailableException exception)
        {
            throw new SourceException(exception.Message);
        }
        catch (BusinessException exception)
        {
            throw new SourceException(exception.Message);
        }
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

    private static SourceValue ReadSystem(SystemSourceOptions options)
    {
        switch (options.Metric)
        {
            case SystemMetric.CpuLoad:
                var load = SystemStats.CpuLoad();
                return new SourceValue
                {
                    Value = load, Unit = "%", Icon = "cpu", DefaultFormat = "{value} {unit}",
                    Details = [new("Prozessor", $"{WidgetFormat.Number(load, 1)} %"), new("Kerne", Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture))],
                };
            case SystemMetric.CpuTemperature:
                var temperature = SystemStats.CpuTemperature();
                return new SourceValue { Value = temperature, Unit = "°C", Icon = "thermometer", DefaultFormat = "{value}{unit}", Details = [new("Temperatur", $"{WidgetFormat.Number(temperature, 1)} °C")] };
            case SystemMetric.Memory:
                var memory = SystemStats.Memory();
                return new SourceValue
                {
                    Value = memory.Percent, Unit = "%", Icon = "memory", DefaultFormat = "{value} {unit}",
                    Details = [new("Belegt", WidgetFormat.Bytes(memory.Used)), new("Frei", WidgetFormat.Bytes(memory.Total - memory.Used)), new("Gesamt", WidgetFormat.Bytes(memory.Total))],
                };
            case SystemMetric.Network:
                var network = SystemStats.Network(options.Target);
                var down = network.ReceivedPerSecond * 8 / 1_000_000;
                var up = network.SentPerSecond * 8 / 1_000_000;
                return new SourceValue
                {
                    Value = down, Value2 = up, Unit = "Mbit/s", Icon = "arrow-up-down", DefaultDecimals = 1, DefaultFormat = "↓ {value} {unit}|↑ {value2} {unit}",
                    Details = [new("Download", $"{WidgetFormat.Number(down, 1)} Mbit/s"), new("Upload", $"{WidgetFormat.Number(up, 1)} Mbit/s"), new("Adapter", network.Adapter)],
                };
            case SystemMetric.Disk:
                var disk = SystemStats.Disk(options.Target);
                return new SourceValue
                {
                    Value = disk.UsedPercent, Unit = "%", Icon = "hard-drive", DefaultFormat = "{value} {unit}",
                    Details = [new("Laufwerk", disk.Name), new("Belegt", WidgetFormat.Bytes(disk.Used)), new("Frei", WidgetFormat.Bytes(disk.Free)), new("Gesamt", WidgetFormat.Bytes(disk.Total))],
                };
            case SystemMetric.Battery:
                var battery = SystemStats.Battery() ?? throw new UnavailableException("Dieser Computer hat keinen Akku.");
                var state = battery.Charging ? "lädt" : battery.OnPower ? "am Netz" : "Akku";
                var details = new List<ReadingDetail> { new("Ladung", $"{WidgetFormat.Number(battery.Percent, 0)} %"), new("Zustand", state) };
                if (battery.Remaining is { } remaining)
                {
                    details.Add(new ReadingDetail(battery.Charging ? "Voll in" : "Restzeit", WidgetFormat.Duration(remaining)));
                }

                return new SourceValue { Value = battery.Percent, Unit = "%", Text = state, Icon = battery.Charging ? "battery-charging" : "battery", DefaultFormat = "{value} {unit}", Details = details };
            default:
                var uptime = SystemStats.Uptime();
                return new SourceValue
                {
                    Value = uptime.TotalHours, Text = WidgetFormat.Duration(uptime), Unit = "h", Icon = "clock", DefaultFormat = "{text}",
                    Details = [new("Läuft seit", WidgetFormat.Duration(uptime)), new("Gestartet", (AppClock.Now - uptime).ToString("dd.MM.yyyy HH:mm", WidgetFormat.German))],
                };
        }
    }

    // ---- Home Assistant ------------------------------------------------------------------------------------------------

    private static async Task<SourceValue> ReadHomeAssistantAsync(HomeAssistantSourceOptions options, CancellationToken cancellationToken)
    {
        var connection = ConnectionService.Get(options.ConnectionId) ?? throw new SourceException("Die Datenquelle gibt es nicht mehr.");
        var token = ConnectionService.SecretOf(connection.Id);
        switch (options.Mode)
        {
            case HomeAssistantMode.Count:
                var states = await HomeAssistantClient.StatesAsync(connection, token, cancellationToken);
                var prefix = options.Domain + ".";
                var inDomain = states.EnumerateArray().Where(state => (state.GetProperty("entity_id").GetString() ?? "").StartsWith(prefix, StringComparison.Ordinal)).ToList();
                var counted = inDomain.Where(state => string.Equals(state.GetProperty("state").GetString(), options.CountedState, StringComparison.OrdinalIgnoreCase)).ToList();
                return new SourceValue
                {
                    Value = counted.Count, Icon = "home", DefaultFormat = "{value} von " + inDomain.Count,
                    Details = counted.Take(12).Select(state => new ReadingDetail(FriendlyName(state), options.CountedState)).ToList(),
                    Tooltip = counted.Count == 0 ? $"Keine {options.Domain} im Zustand „{options.CountedState}“" : string.Join(", ", counted.Take(8).Select(FriendlyName)),
                };
            case HomeAssistantMode.Sum:
                double sum = 0;
                var unit = "";
                var sumDetails = new List<ReadingDetail>();
                foreach (var entity in options.Entities)
                {
                    var state = await HomeAssistantClient.StateAsync(connection, token, entity, cancellationToken);
                    var number = WidgetFormat.ParseNumber(state.GetProperty("state").GetString() ?? "");
                    if (number is { } value)
                    {
                        sum += value;
                    }

                    unit = unit.Length > 0 ? unit : UnitOf(state);
                    sumDetails.Add(new ReadingDetail(FriendlyName(state), $"{state.GetProperty("state").GetString()} {UnitOf(state)}".Trim()));
                }

                return new SourceValue { Value = sum, Unit = unit, Icon = "zap", DefaultFormat = "{value} {unit}", DefaultDecimals = Math.Abs(sum) < 10 ? 2 : 0, Details = sumDetails };
            default:
                var entityState = await HomeAssistantClient.StateAsync(connection, token, options.Entities[0], cancellationToken);
                var text = options.Attribute.Length > 0
                    ? entityState.TryGetProperty("attributes", out var attributes) && attributes.TryGetProperty(options.Attribute, out var attribute) ? JsonPath.TextOf(attribute) : "–"
                    : entityState.GetProperty("state").GetString() ?? "";
                var stateUnit = options.Attribute.Length > 0 ? "" : UnitOf(entityState);
                var numeric = WidgetFormat.ParseNumber(text);
                var isNumber = numeric is not null && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
                var unavailable = text is "unavailable" or "unknown";
                return new SourceValue
                {
                    Value = isNumber ? numeric : null,
                    Text = unavailable ? "nicht verfügbar" : StateWord(text),
                    Unit = stateUnit,
                    Icon = IconOf(options.Entities[0]),
                    Status = unavailable ? WidgetStatus.Warning : null,
                    DefaultFormat = isNumber ? "{value} {unit}" : "{text}",
                    DefaultDecimals = isNumber && text.Contains('.') ? 1 : 0,
                    Details = [new("Entität", FriendlyName(entityState)), new("Zustand", $"{text} {stateUnit}".Trim()), new("Geändert", ChangedAt(entityState))],
                };
        }
    }

    private static string FriendlyName(JsonElement state) =>
        state.TryGetProperty("attributes", out var attributes) && attributes.TryGetProperty("friendly_name", out var name) && name.GetString() is { Length: > 0 } friendly
            ? friendly
            : state.GetProperty("entity_id").GetString() ?? "";

    private static string UnitOf(JsonElement state) =>
        state.TryGetProperty("attributes", out var attributes) && attributes.TryGetProperty("unit_of_measurement", out var unit) ? unit.GetString() ?? "" : "";

    private static string ChangedAt(JsonElement state) =>
        state.TryGetProperty("last_changed", out var changed) && DateTimeOffset.TryParse(changed.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)
            ? when.ToLocalTime().ToString("dd.MM. HH:mm", WidgetFormat.German)
            : "–";

    /// <summary>The German word of a state of Home Assistant (on → an).</summary>
    private static string StateWord(string state) => state switch
    {
        "on" => "an",
        "off" => "aus",
        "open" => "offen",
        "closed" => "zu",
        "locked" => "abgeschlossen",
        "unlocked" => "offen",
        "home" => "zu Hause",
        "not_home" => "unterwegs",
        "playing" => "spielt",
        "paused" => "pausiert",
        "idle" => "bereit",
        _ => state,
    };

    private static string IconOf(string entity) => entity.Split('.')[0] switch
    {
        "light" => "lightbulb",
        "switch" => "power",
        "sensor" => "activity",
        "binary_sensor" => "activity",
        "climate" => "thermometer",
        "lock" => "lock",
        "media_player" => "play",
        "person" or "device_tracker" => "user",
        _ => "home",
    };

    // ---- UniFi ---------------------------------------------------------------------------------------------------------

    private static async Task<SourceValue> ReadUniFiAsync(UniFiSourceOptions options, CancellationToken cancellationToken)
    {
        var connection = ConnectionService.Get(options.ConnectionId) ?? throw new SourceException("Die Datenquelle gibt es nicht mehr.");
        var health = await UniFiClient.HealthAsync(connection, ConnectionService.SecretOf(connection.Id), cancellationToken);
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
                return new SourceValue
                {
                    Value = down, Value2 = up, Unit = "Mbit/s", Icon = "arrow-up-down", Status = status, DefaultDecimals = 1,
                    DefaultFormat = "↓ {value} {unit}|↑ {value2} {unit}",
                    Details = [new("Download", $"{WidgetFormat.Number(down, 1)} Mbit/s"), new("Upload", $"{WidgetFormat.Number(up, 1)} Mbit/s"), .. details],
                };
        }
    }

    private static double? Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? JsonPath.NumberOf(value) : null;

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // ---- Web -----------------------------------------------------------------------------------------------------------

    private static async Task<SourceValue> ReadWebAsync(Widget widget, CancellationToken cancellationToken)
    {
        var options = widget.Web;
        string url, headerName, secret;
        var allowInvalid = false;
        var name = widget.Name;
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
            secret = headerName.Length > 0 ? WidgetService.WebSecretOf(widget.Id) : "";
        }

        var (body, _) = await WebClient.GetAsync(url, headerName, secret, allowInvalid, name, cancellationToken);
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
            throw new SourceException("Die Antwort ist kein JSON – ohne Pfad zeigt das Widget den Text.");
        }

        var first = JsonPath.Select(root, options.JsonPath) ?? throw new SourceException($"„{options.JsonPath}“ steht nicht in der Antwort.");
        var second = options.SecondJsonPath.Length > 0 ? JsonPath.Select(root, options.SecondJsonPath) : null;
        var firstNumber = JsonPath.NumberOf(first);
        var firstText = JsonPath.TextOf(first);
        var details = new List<ReadingDetail> { new(options.JsonPath, firstText) };
        if (second is { } secondElement)
        {
            details.Add(new ReadingDetail(options.SecondJsonPath, JsonPath.TextOf(secondElement)));
        }

        return new SourceValue
        {
            Value = first.ValueKind is JsonValueKind.Number || firstNumber is not null && first.ValueKind == JsonValueKind.String && double.TryParse(firstText, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? firstNumber : null,
            Value2 = second is { } secondValue ? JsonPath.NumberOf(secondValue) : null,
            Text = firstText.Length > 80 ? firstText[..80] + "…" : firstText,
            Icon = "globe",
            DefaultFormat = second is null ? "{value}" : "{value}|{value2}",
            DefaultDecimals = firstNumber is { } value && Math.Abs(value % 1) > 0.0001 ? 1 : 0,
            Details = details,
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

    /// <summary>Tests: the answer time of a host (null: no answer) instead of a real ping.</summary>
    internal static Func<string, long?>? PingForTests { get; set; }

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
}
