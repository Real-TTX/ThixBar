using System.Globalization;
using System.Text.Json;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// The entities of Home Assistant as ThixBar knows them, and what the window of a widget does with them: switch a light, a socket, a fan on and
/// off, dim a light, set the temperature and mode of a thermostat, open and close a cover, run a scene or script, play and pause a player.
/// The form asks for the entities and rooms of a data source; the dashboard window gets its address and the sign-in with the token of the data
/// source. Every call checks the policy (DisableNetwork) and turns a failure into a <see cref="BusinessException"/> in words.
/// </summary>
public static class HomeAssistantEntities
{
    /// <summary>An entity from its state in the answer of Home Assistant.</summary>
    public static EntityState StateOf(Guid connectionId, JsonElement state)
    {
        var attributes = state.TryGetProperty("attributes", out var found) && found.ValueKind == JsonValueKind.Object ? found : default;
        double? Number(string name) => attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty(name, out var value) ? JsonPath.NumberOf(value) : null;
        string Text(string name) => attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty(name, out var value) ? JsonPath.TextOf(value) : "";
        var entityId = state.TryGetProperty("entity_id", out var id) ? id.GetString() ?? "" : "";
        var stateText = state.TryGetProperty("state", out var raw) ? raw.GetString() ?? "" : "";
        var modes = attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty("supported_color_modes", out var colorModes) && colorModes.ValueKind == JsonValueKind.Array
            ? colorModes.EnumerateArray().Select(JsonPath.TextOf).ToList()
            : [];
        var hvacModes = attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty("hvac_modes", out var hvac) && hvac.ValueKind == JsonValueKind.Array
            ? hvac.EnumerateArray().Select(JsonPath.TextOf).Where(mode => mode.Length > 0).ToList()
            : [];
        var brightness = Number("brightness");
        var volume = Number("volume_level");
        return new EntityState
        {
            ConnectionId = connectionId,
            EntityId = entityId,
            Name = NameOf(state),
            State = stateText,
            Unit = Text("unit_of_measurement"),
            Brightness = brightness is { } level ? Math.Round(level / 255 * 100) : null,
            CanDim = entityId.StartsWith("light.", StringComparison.Ordinal) && (brightness is not null || modes.Any(mode => mode is not ("onoff" or ""))),
            CurrentTemperature = Number("current_temperature"),
            TargetTemperature = Number("temperature"),
            MinTemperature = Number("min_temp") ?? 7,
            MaxTemperature = Number("max_temp") ?? 35,
            TemperatureStep = Number("target_temp_step") is { } step and > 0 ? step : 0.5,
            HvacModes = hvacModes,
            Position = Number("current_position"),
            Volume = volume is { } loudness ? Math.Round(loudness * 100) : null,
            Changed = state.TryGetProperty("last_changed", out var changed) && DateTimeOffset.TryParse(changed.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)
                ? when.ToLocalTime().ToString("dd.MM. HH:mm", WidgetFormat.German)
                : "–",
        };
    }

    /// <summary>The friendly name of an entity, else its id.</summary>
    public static string NameOf(JsonElement state) =>
        state.TryGetProperty("attributes", out var attributes) && attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty("friendly_name", out var name)
        && name.GetString() is { Length: > 0 } friendly
            ? friendly
            : state.TryGetProperty("entity_id", out var id) ? id.GetString() ?? "" : "";

    /// <summary>The icon that fits an entity by its domain.</summary>
    public static string IconOf(string entity) => entity.Split('.')[0] switch
    {
        "light" => "lightbulb",
        "switch" or "input_boolean" or "automation" => "power",
        "sensor" or "binary_sensor" => "activity",
        "climate" => "thermometer",
        "lock" => "lock",
        "media_player" => "play",
        "person" or "device_tracker" => "user",
        "fan" => "wind",
        "scene" or "script" or "button" or "input_button" => "play",
        _ => "home",
    };

    /// <summary>The order of the entities of a room in the window: what one switches first, sensors last.</summary>
    public static int Order(string domain) => domain switch
    {
        "light" => 0,
        "switch" or "input_boolean" or "fan" => 1,
        "climate" => 2,
        "cover" => 3,
        "media_player" => 4,
        "scene" or "script" or "button" or "input_button" => 5,
        "lock" => 6,
        "sensor" => 7,
        "binary_sensor" => 8,
        _ => 9,
    };

    /// <summary>Entities one switches on and off.</summary>
    public static bool CanSwitch(string domain) => domain is "light" or "switch" or "input_boolean" or "fan" or "automation" or "siren" or "lock" or "cover" or "media_player";

    /// <summary>Entities one runs (a scene, a script, a button).</summary>
    public static bool CanRun(string domain) => domain is "scene" or "script" or "button" or "input_button";

    /// <summary>Switches an entity over (on ↔ off, open ↔ closed, locked ↔ open) – a scene, script or button runs.</summary>
    public static Task ToggleAsync(EntityState entity, CancellationToken cancellationToken = default)
    {
        if (CanRun(entity.Domain))
        {
            return RunAsync(entity, cancellationToken);
        }

        return entity.Domain switch
        {
            "lock" => CallAsync(entity, entity.State == "locked" ? "lock.unlock" : "lock.lock", null, cancellationToken),
            "cover" => CallAsync(entity, entity.State is "open" or "opening" ? "cover.close_cover" : "cover.open_cover", null, cancellationToken),
            "media_player" => CallAsync(entity, "media_player.media_play_pause", null, cancellationToken),
            "climate" => CallAsync(entity, entity.State == "off" ? "climate.turn_on" : "climate.turn_off", null, cancellationToken),
            _ when CanSwitch(entity.Domain) => CallAsync(entity, $"{entity.Domain}.toggle", null, cancellationToken),
            _ => throw new BusinessException($"„{entity.Name}“ lässt sich nicht schalten."),
        };
    }

    /// <summary>Switches an entity on or off.</summary>
    public static Task SetOnAsync(EntityState entity, bool on, CancellationToken cancellationToken = default) =>
        CallAsync(entity, $"{entity.Domain}.{(on ? "turn_on" : "turn_off")}", null, cancellationToken);

    /// <summary>Dims a light (0 %: off).</summary>
    public static Task SetBrightnessAsync(EntityState entity, double percent, CancellationToken cancellationToken = default) => percent <= 0
        ? CallAsync(entity, "light.turn_off", null, cancellationToken)
        : CallAsync(entity, "light.turn_on", new() { ["brightness_pct"] = (int)Math.Round(Math.Clamp(percent, 1, 100)) }, cancellationToken);

    /// <summary>The temperature a thermostat aims at (within its limits, in its steps).</summary>
    public static Task SetTemperatureAsync(EntityState entity, double celsius, CancellationToken cancellationToken = default)
    {
        var step = entity.TemperatureStep > 0 ? entity.TemperatureStep : 0.5;
        var value = Math.Clamp(Math.Round(celsius / step) * step, entity.MinTemperature, entity.MaxTemperature);
        return CallAsync(entity, "climate.set_temperature", new() { ["temperature"] = value }, cancellationToken);
    }

    /// <summary>The mode of a thermostat (heat, off, auto …).</summary>
    public static Task SetHvacModeAsync(EntityState entity, string mode, CancellationToken cancellationToken = default)
    {
        if (!entity.HvacModes.Contains(mode))
        {
            throw new BusinessException($"„{entity.Name}“ kennt den Modus „{mode}“ nicht.");
        }

        return CallAsync(entity, "climate.set_hvac_mode", new() { ["hvac_mode"] = mode }, cancellationToken);
    }

    /// <summary>A cover: open, close or stop.</summary>
    public static Task CoverAsync(EntityState entity, string command, CancellationToken cancellationToken = default) => command switch
    {
        "open" => CallAsync(entity, "cover.open_cover", null, cancellationToken),
        "close" => CallAsync(entity, "cover.close_cover", null, cancellationToken),
        "stop" => CallAsync(entity, "cover.stop_cover", null, cancellationToken),
        _ => throw new BusinessException("Diesen Befehl gibt es nicht."),
    };

    /// <summary>A media player: play/pause, next, previous.</summary>
    public static Task MediaAsync(EntityState entity, string command, CancellationToken cancellationToken = default) => command switch
    {
        "play_pause" => CallAsync(entity, "media_player.media_play_pause", null, cancellationToken),
        "next" => CallAsync(entity, "media_player.media_next_track", null, cancellationToken),
        "previous" => CallAsync(entity, "media_player.media_previous_track", null, cancellationToken),
        _ => throw new BusinessException("Diesen Befehl gibt es nicht."),
    };

    /// <summary>The volume of a media player (0–100 %).</summary>
    public static Task SetVolumeAsync(EntityState entity, double percent, CancellationToken cancellationToken = default) =>
        CallAsync(entity, "media_player.volume_set", new() { ["volume_level"] = Math.Round(Math.Clamp(percent, 0, 100)) / 100 }, cancellationToken);

    /// <summary>Runs a scene, a script, presses a button.</summary>
    public static Task RunAsync(EntityState entity, CancellationToken cancellationToken = default) => entity.Domain switch
    {
        "scene" => CallAsync(entity, "scene.turn_on", null, cancellationToken),
        "script" => CallAsync(entity, "script.turn_on", null, cancellationToken),
        "button" => CallAsync(entity, "button.press", null, cancellationToken),
        "input_button" => CallAsync(entity, "input_button.press", null, cancellationToken),
        _ => throw new BusinessException($"„{entity.Name}“ lässt sich nicht ausführen."),
    };

    /// <summary>Every entity of a data source (the form's choice), sorted by name.</summary>
    public static async Task<IReadOnlyList<EntityChoice>> ListAsync(Guid connectionId, CancellationToken cancellationToken = default)
    {
        var (connection, token) = Open(connectionId);
        try
        {
            var states = await HomeAssistantClient.StatesAsync(connection, token, cancellationToken);
            return states.EnumerateArray()
                .Select(state => new EntityChoice(state.TryGetProperty("entity_id", out var id) ? id.GetString() ?? "" : "", NameOf(state)))
                .Where(choice => choice.EntityId.Length > 0)
                .OrderBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (SourceException exception)
        {
            throw new BusinessException(exception.Message, "Connection");
        }
    }

    /// <summary>The rooms (areas) of a data source, by name.</summary>
    public static async Task<IReadOnlyList<string>> AreasAsync(Guid connectionId, CancellationToken cancellationToken = default)
    {
        var (connection, token) = Open(connectionId);
        try
        {
            var answer = await HomeAssistantClient.RenderTemplateAsync(connection, token, "{{ areas() | map('area_name') | list | tojson }}", cancellationToken);
            return WidgetSources.ParseList(answer).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (SourceException exception)
        {
            throw new BusinessException(exception.Message, "Connection");
        }
    }

    /// <summary>
    /// A dashboard of Home Assistant in ThixBar's own window: its address ("lovelace/0" below the data source, empty: the overview) and the script
    /// that signs the page in with the token of this computer (Home Assistant keeps its sign-in in the page's storage; the script writes it only
    /// on the page of the data source, never elsewhere). The sidebar can stay closed.
    /// </summary>
    public static (Uri Address, string SignInScript) Dashboard(Guid connectionId, string path, bool hideSidebar = true)
    {
        var (connection, token) = Open(connectionId);
        if (!Uri.TryCreate(connection.Url, UriKind.Absolute, out var source) || source.Scheme is not ("http" or "https"))
        {
            throw new BusinessException("Die Adresse der Datenquelle ist keine Web-Adresse (https://…).", "Connection");
        }

        var origin = source.GetLeftPart(UriPartial.Authority);
        var trimmed = path.Trim();
        var address = Uri.TryCreate(trimmed, UriKind.Absolute, out var full) && full.Scheme is "http" or "https"
            ? full
            : new Uri(connection.Url.TrimEnd('/') + "/" + (trimmed.Length > 0 ? trimmed.TrimStart('/') : "lovelace/0"));
        if (address.Scheme is not ("http" or "https"))
        {
            throw new BusinessException("Das Dashboard ist keine Web-Adresse.", "Connection");
        }
        var tokens = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["access_token"] = token,
            ["token_type"] = "Bearer",
            ["expires_in"] = 1800,
            ["hassUrl"] = origin,
            ["clientId"] = origin + "/",
            ["expires"] = 4102444800000,
            ["refresh_token"] = "",
        });
        var script = $$"""
            (function () {
              try {
                if (location.origin !== {{JsonSerializer.Serialize(origin)}}) { return; }
                var tokens = {{tokens}};
                var current = localStorage.getItem("hassTokens");
                if (tokens.access_token && (!current || JSON.parse(current).access_token !== tokens.access_token)) {
                  localStorage.setItem("hassTokens", JSON.stringify(tokens));
                }
                {{(hideSidebar ? "localStorage.setItem(\"dockedSidebar\", JSON.stringify(\"always_hidden\"));" : "")}}
              } catch (e) { }
            })();
            """;
        return (address, token.Length > 0 ? script : "");
    }

    private static (Connection Connection, string Token) Open(Guid connectionId)
    {
        AccessPolicy.EnsureNetworkAllowed();
        var connection = ConnectionService.Get(connectionId);
        if (connection is not { Kind: ConnectionKind.HomeAssistant })
        {
            throw new BusinessException("Diese Home-Assistant-Datenquelle gibt es nicht mehr.", "Connection");
        }

        return (connection, ConnectionService.SecretOf(connection.Id));
    }

    private static async Task CallAsync(EntityState entity, string service, Dictionary<string, object?>? data, CancellationToken cancellationToken)
    {
        var (connection, token) = Open(entity.ConnectionId);
        var body = data ?? [];
        body["entity_id"] = entity.EntityId;
        try
        {
            await HomeAssistantClient.CallServiceAsync(connection, token, service, body, cancellationToken);
        }
        catch (SourceException exception)
        {
            throw new BusinessException(exception.Message);
        }
    }
}
