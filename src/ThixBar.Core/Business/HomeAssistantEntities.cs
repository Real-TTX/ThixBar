using System.Globalization;
using System.Text.Json;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// The entities of Home Assistant as ThixBar knows them, and what the window of a widget does with them: switch a light, a socket, a fan on and
/// off, dim a light, set the temperature and mode of a thermostat, open and close a cover, run a scene or script, play and pause a player.
/// The form asks for the catalog of a data source (entities with state, room and attributes, the rooms – kept a minute), and filters, groups and counts it; the dashboard window gets its address and the sign-in with the token of the data
/// source. Every call checks the policy (DisableNetwork) and turns a failure into a <see cref="BusinessException"/> in words.
/// </summary>
public static class HomeAssistantEntities
{
    /// <summary>How long the form's catalog of a data source is kept (the picker has "Neu laden").</summary>
    private static readonly TimeSpan CatalogTime = TimeSpan.FromMinutes(1);
    private static readonly Dictionary<Guid, HomeAssistantCatalog> Catalogs = [];
    private static readonly Dictionary<Guid, Task<HomeAssistantCatalog>> Loading = [];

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
                ? when.ToLocalTime().ToString($"{DayMonthPattern(WidgetFormat.Culture)} {WidgetFormat.Culture.DateTimeFormat.ShortTimePattern}", WidgetFormat.Culture)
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
        "fritzbox" => "wifi",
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
            _ => throw new BusinessException(F("„{0}“ lässt sich nicht schalten.", "“{0}” can’t be switched.", entity.Name)),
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
            throw new BusinessException(F("„{0}“ kennt den Modus „{1}“ nicht.", "“{0}” doesn’t know the mode “{1}”.", entity.Name, mode));
        }

        return CallAsync(entity, "climate.set_hvac_mode", new() { ["hvac_mode"] = mode }, cancellationToken);
    }

    /// <summary>A cover: open, close or stop.</summary>
    public static Task CoverAsync(EntityState entity, string command, CancellationToken cancellationToken = default) => command switch
    {
        "open" => CallAsync(entity, "cover.open_cover", null, cancellationToken),
        "close" => CallAsync(entity, "cover.close_cover", null, cancellationToken),
        "stop" => CallAsync(entity, "cover.stop_cover", null, cancellationToken),
        _ => throw new BusinessException(T("Diesen Befehl gibt es nicht.", "This command doesn’t exist.")),
    };

    /// <summary>A media player: play/pause, next, previous.</summary>
    public static Task MediaAsync(EntityState entity, string command, CancellationToken cancellationToken = default) => command switch
    {
        "play_pause" => CallAsync(entity, "media_player.media_play_pause", null, cancellationToken),
        "next" => CallAsync(entity, "media_player.media_next_track", null, cancellationToken),
        "previous" => CallAsync(entity, "media_player.media_previous_track", null, cancellationToken),
        _ => throw new BusinessException(T("Diesen Befehl gibt es nicht.", "This command doesn’t exist.")),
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
        _ => throw new BusinessException(F("„{0}“ lässt sich nicht ausführen.", "“{0}” can’t be run.", entity.Name)),
    };

    /// <summary>Every entity of a data source (the form's choice) with state, room and attributes, sorted by name.</summary>
    public static async Task<IReadOnlyList<EntityChoice>> ListAsync(Guid connectionId, CancellationToken cancellationToken = default) =>
        (await CatalogAsync(connectionId, cancellationToken: cancellationToken)).Entities;

    /// <summary>
    /// What the form offers of a data source: every entity (one call for the states) and the rooms with their entities (one template call –
    /// <c>area_entities</c> includes the entities of the devices in a room). The template API is for administrators only: when it fails the
    /// catalog has no rooms and says why, the entities are still there. Kept a minute per data source; <paramref name="reload"/> asks again.
    /// </summary>
    public static async Task<HomeAssistantCatalog> CatalogAsync(Guid connectionId, bool reload = false, CancellationToken cancellationToken = default)
    {
        Task<HomeAssistantCatalog> loading;
        lock (Catalogs)
        {
            if (!reload && Catalogs.TryGetValue(connectionId, out var known) && AppClock.UtcNow - known.Loaded < CatalogTime)
            {
                return known;
            }

            // several values of one form ask at once: one request
            if (reload || !Loading.TryGetValue(connectionId, out loading!))
            {
                loading = LoadCatalogAsync(connectionId, cancellationToken);
                Loading[connectionId] = loading;
            }
        }

        try
        {
            return await loading;
        }
        finally
        {
            lock (Catalogs)
            {
                if (Loading.TryGetValue(connectionId, out var current) && current == loading)
                {
                    Loading.Remove(connectionId);
                }
            }
        }
    }

    private static async Task<HomeAssistantCatalog> LoadCatalogAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        await Task.Yield(); // never under the lock of the caller
        var (connection, token) = Open(connectionId);
        JsonElement states;
        try
        {
            states = await HomeAssistantClient.StatesAsync(connection, token, cancellationToken);
        }
        catch (SourceException exception)
        {
            throw new BusinessException(exception.Message, "Connection");
        }

        IReadOnlyList<(string Id, string Name, IReadOnlyList<string> Entities)>? areas = null;
        var problem = "";
        try
        {
            areas = ParseAreas(await HomeAssistantClient.RenderTemplateAsync(connection, token, AreasTemplate, cancellationToken));
        }
        catch (SourceException exception)
        {
            problem = F("Ohne Räume: {0} Die Räume liest ThixBar über die Template-API von Home Assistant, und die erlaubt nur das Token eines Administrators.",
                "No rooms: {0} ThixBar reads the rooms through the template API of Home Assistant, which only allows the token of an administrator.", exception.Message);
        }

        var entities = states.ValueKind == JsonValueKind.Array ? states.EnumerateArray().Select(ChoiceOf).Where(choice => choice.EntityId.Length > 0).ToList() : [];
        var catalog = CatalogOf(entities, areas, problem);
        Remember(connectionId, catalog);
        return catalog;
    }

    /// <summary>
    /// A catalog from entities and the rooms with the ids of their entities (null: the rooms are unknown, <paramref name="roomsProblem"/> says
    /// why): every entity learns its room, the rooms are sorted by name and hold the entities that exist.
    /// </summary>
    public static HomeAssistantCatalog CatalogOf(IEnumerable<EntityChoice> entities, IReadOnlyList<(string Id, string Name, IReadOnlyList<string> Entities)>? areas, string roomsProblem = "")
    {
        var roomOf = new Dictionary<string, (string Id, string Name)>(StringComparer.Ordinal);
        foreach (var (id, name, members) in areas ?? [])
        {
            foreach (var member in members)
            {
                roomOf.TryAdd(member, (id, name));
            }
        }

        var all = entities
            .Select(entity => roomOf.TryGetValue(entity.EntityId, out var room) ? entity with { AreaId = room.Id, Area = room.Name } : entity)
            .OrderBy(entity => entity.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entity => entity.EntityId, StringComparer.Ordinal)
            .ToList();
        var rooms = (areas ?? [])
            .Select(area => new RoomChoice(area.Id, area.Name, all.Where(entity => entity.AreaId == area.Id).OrderBy(entity => Order(entity.Domain)).ThenBy(entity => entity.Name, StringComparer.CurrentCultureIgnoreCase).ToList()))
            .OrderBy(room => room.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new HomeAssistantCatalog { Entities = all, Rooms = rooms, RoomsProblem = areas is null ? roomsProblem : "", Loaded = AppClock.UtcNow };
    }

    /// <summary>Keeps a catalog for a data source (the snapshots give theirs, no source is asked).</summary>
    public static void Remember(Guid connectionId, HomeAssistantCatalog catalog)
    {
        lock (Catalogs)
        {
            Catalogs[connectionId] = catalog;
        }
    }

    /// <summary>The kind of an entity by its domain (the filter chips of the picker).</summary>
    public static EntityType KindOf(string domain) => domain switch
    {
        "light" => EntityType.Light,
        "switch" or "input_boolean" or "fan" or "lock" or "siren" or "automation" or "button" or "input_button" => EntityType.Switch,
        "sensor" or "binary_sensor" => EntityType.Sensor,
        "climate" or "water_heater" or "humidifier" => EntityType.Climate,
        "cover" or "valve" => EntityType.Cover,
        "media_player" => EntityType.Media,
        "person" or "device_tracker" => EntityType.Person,
        _ => EntityType.Other,
    };

    /// <summary>How many entities of each kind there are (every kind, zero included).</summary>
    public static IReadOnlyDictionary<EntityType, int> KindCounts(IEnumerable<EntityChoice> entities)
    {
        var counts = Enum.GetValues<EntityType>().ToDictionary(kind => kind, _ => 0);
        foreach (var entity in entities)
        {
            counts[KindOf(entity.Domain)]++;
        }

        return counts;
    }

    /// <summary>
    /// Whether an entity fits the search: every word of it (in any order) is part of its name, its id or its room – "wohn licht" finds
    /// "Wohnzimmer Licht" and "Deckenlicht" in the room "Wohnzimmer". Case does not matter, nor "ü" against "ue".
    /// </summary>
    public static bool Matches(EntityChoice entity, string? search)
    {
        var words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return true;
        }

        var haystack = Fold($"{entity.Name} {entity.EntityId} {entity.Area}");
        return words.All(word => haystack.Contains(Fold(word), StringComparison.Ordinal));
    }

    /// <summary>Whether a room fits the search: every word is part of its name or of the name of something in it.</summary>
    public static bool Matches(RoomChoice room, string? search)
    {
        var words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var haystack = Fold($"{room.Name} {room.Id} {string.Join(' ', room.Entities.Select(entity => entity.Name))}");
        return words.All(word => haystack.Contains(Fold(word), StringComparison.Ordinal));
    }

    /// <summary>The entities that fit the search, of a kind (null: every kind) and in a room (null: every room, "": those in none).</summary>
    public static IReadOnlyList<EntityChoice> Filter(IEnumerable<EntityChoice> entities, string? search, EntityType? kind = null, string? areaId = null) =>
        entities.Where(entity => (kind is null || KindOf(entity.Domain) == kind) && (areaId is null || entity.AreaId == areaId) && Matches(entity, search)).ToList();

    /// <summary>The entities under their rooms: the rooms by name, within a room what one switches first, the entities in no room last ("Ohne Raum").</summary>
    public static IReadOnlyList<EntityGroup> Group(IEnumerable<EntityChoice> entities) =>
        entities
            .GroupBy(entity => (entity.AreaId, entity.Area))
            .OrderBy(group => group.Key.AreaId.Length == 0)
            .ThenBy(group => group.Key.Area, StringComparer.CurrentCultureIgnoreCase)
            .Select(group => new EntityGroup(group.Key.AreaId, group.Key.AreaId.Length == 0 ? T("Ohne Raum", "No room") : group.Key.Area,
                group.OrderBy(entity => Order(entity.Domain)).ThenBy(entity => entity.Name, StringComparer.CurrentCultureIgnoreCase).ToList()))
            .ToList();

    /// <summary>The domains present with how many entities each has, the most first (Count: the domain to count).</summary>
    public static IReadOnlyList<DomainChoice> Domains(IEnumerable<EntityChoice> entities) =>
        entities.GroupBy(entity => entity.Domain)
            .Select(group => new DomainChoice(group.Key, group.Count()))
            .OrderByDescending(choice => choice.Count)
            .ThenBy(choice => choice.Domain, StringComparer.Ordinal)
            .ToList();

    /// <summary>The states the entities of a domain have now, the most frequent first (Count: the state to count).</summary>
    public static IReadOnlyList<StateChoice> States(IEnumerable<EntityChoice> entities, string domain) =>
        entities.Where(entity => entity.Domain == domain.Trim() && entity.State.Length > 0)
            .GroupBy(entity => entity.State)
            .Select(group => new StateChoice(group.Key, group.Count()))
            .OrderByDescending(choice => choice.Count)
            .ThenBy(choice => choice.State, StringComparer.Ordinal)
            .ToList();

    /// <summary>The state of an entity in words, with its unit: "21,5 °C", "an", "nicht verfügbar" – a thermostat with the temperature in the room ("heizt · 21,5 °C").</summary>
    public static string StateText(EntityChoice entity)
    {
        if (JsonPath.PlainNumber(entity.State) is { } number)
        {
            var dot = entity.State.IndexOf('.', StringComparison.Ordinal);
            var decimals = dot < 0 ? 0 : Math.Min(2, entity.State.Length - dot - 1);
            return $"{WidgetFormat.Number(number, decimals)} {entity.Unit}".Trim();
        }

        var word = $"{WidgetSources.StateWord(entity.State)} {entity.Unit}".Trim();
        return entity.Domain == "climate" && JsonPath.PlainNumber(AttributeOf(entity, "current_temperature")) is { } current
            ? $"{word} · {WidgetFormat.Number(current, 1)} °C"
            : word;
    }

    /// <summary>Whether an entity is on (a light, a switch, a heating thermostat, a playing player, an open cover).</summary>
    public static bool IsOn(EntityChoice entity) => new EntityState { EntityId = entity.EntityId, State = entity.State }.IsOn;

    /// <summary>What is in a room in a few words: "4 Lichter, 2 an · 21,5 °C" (lights, the temperature measured there, else how many things).</summary>
    public static string RoomSummary(RoomChoice room)
    {
        var parts = new List<string>();
        var lights = room.Entities.Where(entity => entity.Domain == "light").ToList();
        if (lights.Count > 0)
        {
            var on = lights.Count(IsOn);
            parts.Add(lights.Count == 1 ? on == 1 ? T("1 Licht, an", "1 light, on") : T("1 Licht, aus", "1 light, off") : F("{0} Lichter, {1} an", "{0} lights, {1} on", lights.Count, on));
        }

        var temperature = room.Entities
            .Where(entity => entity.Domain == "sensor" && AttributeOf(entity, "device_class") == "temperature")
            .Select(entity => JsonPath.PlainNumber(entity.State)).FirstOrDefault(number => number is not null)
            ?? room.Entities.Where(entity => entity.Domain == "climate").Select(entity => JsonPath.PlainNumber(AttributeOf(entity, "current_temperature"))).FirstOrDefault(number => number is not null);
        if (temperature is { } celsius)
        {
            parts.Add($"{WidgetFormat.Number(celsius, 1)} °C");
        }

        if (parts.Count == 0)
        {
            parts.Add(room.Entities.Count == 0 ? T("leer", "empty") : room.Entities.Count == 1 ? T("1 Gerät", "1 device") : F("{0} Geräte", "{0} devices", room.Entities.Count));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>The value of an attribute of an entity as text, empty when it has none.</summary>
    public static string AttributeOf(EntityChoice entity, string name) => entity.Attributes.FirstOrDefault(attribute => attribute.Name == name)?.Value ?? "";

    /// <summary>The rooms with the entities in them, in one template call: [{"id": …, "name": …, "entities": […]}, …].</summary>
    internal const string AreasTemplate =
        "{% set ns = namespace(rooms=[]) %}{% for area in areas() %}{% set ns.rooms = ns.rooms + [{\"id\": area, \"name\": area_name(area), \"entities\": area_entities(area)}] %}{% endfor %}{{ ns.rooms | tojson }}";

    /// <summary>The answer of <see cref="AreasTemplate"/>; an answer that is no list gives no rooms.</summary>
    internal static IReadOnlyList<(string Id, string Name, IReadOnlyList<string> Entities)> ParseAreas(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json.Trim().Length > 0 ? json : "[]");
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return document.RootElement.EnumerateArray()
                .Where(area => area.ValueKind == JsonValueKind.Object)
                .Select(area =>
                {
                    var id = area.TryGetProperty("id", out var found) ? JsonPath.TextOf(found) : "";
                    var name = area.TryGetProperty("name", out var named) ? JsonPath.TextOf(named) : "";
                    IReadOnlyList<string> members = area.TryGetProperty("entities", out var list) && list.ValueKind == JsonValueKind.Array
                        ? list.EnumerateArray().Select(JsonPath.TextOf).Where(text => text.Length > 0).ToList()
                        : [];
                    return (id, name.Length > 0 ? name : id, members);
                })
                .Where(area => area.id.Length > 0)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    internal static void ResetForTests()
    {
        lock (Catalogs)
        {
            Catalogs.Clear();
            Loading.Clear();
        }
    }

    /// <summary>An entity of the answer of /api/states as a choice.</summary>
    private static EntityChoice ChoiceOf(JsonElement state)
    {
        var id = state.TryGetProperty("entity_id", out var found) ? found.GetString() ?? "" : "";
        var attributes = state.TryGetProperty("attributes", out var all) && all.ValueKind == JsonValueKind.Object
            ? all.EnumerateObject().Where(attribute => attribute.Name != "friendly_name")
                .Select(attribute => new EntityAttribute(attribute.Name, JsonPath.TextOf(attribute.Value)))
                .OrderBy(attribute => attribute.Name, StringComparer.Ordinal).ToList()
            : [];
        return new EntityChoice(id, NameOf(state))
        {
            State = state.TryGetProperty("state", out var raw) && raw.ValueKind == JsonValueKind.String ? raw.GetString() ?? "" : "",
            Unit = attributes.FirstOrDefault(attribute => attribute.Name == "unit_of_measurement")?.Value ?? "",
            Attributes = attributes,
        };
    }

    /// <summary>The culture's short date without the year: "dd.MM." in German ("30.11."), "M/d" in American English.</summary>
    internal static string DayMonthPattern(CultureInfo culture) =>
        culture.DateTimeFormat.ShortDatePattern.Replace("y", "", StringComparison.Ordinal).TrimStart('/', '-', ' ', ',', '.').TrimEnd('/', '-', ' ', ',');

    /// <summary>Text to search in: lower case, umlauts as two letters ("Küche" → "kueche"), "_" as a space.</summary>
    private static string Fold(string text) => text.ToLowerInvariant()
        .Replace("ä", "ae", StringComparison.Ordinal).Replace("ö", "oe", StringComparison.Ordinal).Replace("ü", "ue", StringComparison.Ordinal)
        .Replace("ß", "ss", StringComparison.Ordinal).Replace('_', ' ');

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
            throw new BusinessException(T("Die Adresse der Datenquelle ist keine Web-Adresse (https://…).", "The address of the data source isn’t a web address (https://…)."), "Connection");
        }

        var origin = source.GetLeftPart(UriPartial.Authority);
        var trimmed = path.Trim();
        var address = Uri.TryCreate(trimmed, UriKind.Absolute, out var full) && full.Scheme is "http" or "https"
            ? full
            : new Uri(connection.Url.TrimEnd('/') + "/" + (trimmed.Length > 0 ? trimmed.TrimStart('/') : "lovelace/0"));
        if (address.Scheme is not ("http" or "https"))
        {
            throw new BusinessException(T("Das Dashboard ist keine Web-Adresse.", "The dashboard isn’t a web address."), "Connection");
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
            throw new BusinessException(T("Diese Home-Assistant-Datenquelle gibt es nicht mehr.", "This Home Assistant data source no longer exists."), "Connection");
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
