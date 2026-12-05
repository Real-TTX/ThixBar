using System.Text.Json.Serialization;

namespace ThixBar.Core.Models;

/// <summary>Where a value of a widget comes from.</summary>
public enum WidgetSource
{
    /// <summary>This computer: processor, memory, network, battery, disks, uptime.</summary>
    System = 0,
    HomeAssistant = 1,
    UniFi = 2,

    /// <summary>A web address that answers JSON or text (REST API).</summary>
    Web = 3,

    /// <summary>A script (PowerShell, Shell) whose output is the value.</summary>
    Script = 4,

    /// <summary>The answer time of a host.</summary>
    Ping = 5,

    /// <summary>Date and time (also of another time zone).</summary>
    Clock = 6,

    /// <summary>A FRITZ!Box of AVM: the speed of the internet, the line, the devices online, the guest network (UPnP IGD and TR-064).</summary>
    FritzBox = 7,
}

/// <summary>The systems a widget shows on.</summary>
public enum WidgetPlatforms
{
    All = 0,
    Windows = 1,
    MacOS = 2,
}

public enum SystemMetric
{
    CpuLoad = 0,
    CpuTemperature = 1,
    Memory = 2,

    /// <summary>What the network receives (download, Mbit/s).</summary>
    Network = 3,

    /// <summary>How full a drive is (%); "*" as target: every drive, one value each.</summary>
    Disk = 4,
    Battery = 5,
    Uptime = 6,

    /// <summary>What the network sends (upload, Mbit/s).</summary>
    NetworkUp = 7,

    /// <summary>The free space of a drive (GB); "*" as target: every drive, one value each.</summary>
    DiskFree = 8,
}

public enum HomeAssistantMode
{
    /// <summary>The state of one entity (a sensor: 21,5 °C, a light: an, a thermostat: 21 °C) – switchable entities can be switched.</summary>
    State = 0,

    /// <summary>How many entities of a domain have a state ("8 Lichter an").</summary>
    Count = 1,

    /// <summary>The sum of the states of several entities (power of several plugs).</summary>
    Sum = 2,

    /// <summary>A room (an area of Home Assistant): its temperature and lights in the bar, every entity of it in the window.</summary>
    Area = 3,

    /// <summary>
    /// The energy dashboard of Home Assistant as it is set up there – nothing to choose: the home, the sun, the grid and the battery now and today,
    /// the flows between them, gas, water and the devices.
    /// </summary>
    Energy = 4,
}

public enum UniFiMetric
{
    /// <summary>Download of the WAN (Mbit/s).</summary>
    WanThroughput = 0,

    /// <summary>The clients in the network (Wi-Fi and wired).</summary>
    Clients = 1,

    /// <summary>WAN status with latency and uptime.</summary>
    WanStatus = 2,

    /// <summary>Upload of the WAN (Mbit/s).</summary>
    WanUpload = 3,
}

/// <summary>What a value of a FRITZ!Box reads.</summary>
public enum FritzBoxMetric
{
    /// <summary>Download and upload now (Mbit/s): two answers of one value, the scale the rate of the line.</summary>
    Throughput = 0,

    /// <summary>Download now (Mbit/s).</summary>
    Download = 1,

    /// <summary>Upload now (Mbit/s).</summary>
    Upload = 2,

    /// <summary>The line: the rates it synced at, down and up (Mbit/s) – two answers.</summary>
    Line = 3,

    /// <summary>Online or offline, with the uptime and the external IP address in the details.</summary>
    InternetStatus = 4,

    /// <summary>The devices in the home network that are online now (the host list, TR-064).</summary>
    Devices = 5,

    /// <summary>The guest network (Wi-Fi) on or off, its name in the details – it switches like a switch of Home Assistant.</summary>
    GuestWifi = 6,
}

public enum ScriptShell
{
    /// <summary>Windows PowerShell 5.1 (powershell.exe) – or PowerShell 7 (pwsh) when that is all there is.</summary>
    PowerShell = 0,

    /// <summary>PowerShell 7 (pwsh), also on macOS.</summary>
    Pwsh = 1,

    /// <summary>/bin/zsh on macOS, cmd.exe on Windows.</summary>
    Shell = 2,
}

/// <summary>What a click or a quick action does.</summary>
public enum ActionKind
{
    None = 0,

    /// <summary>Opens the widget's window (values, controls, chart, quick actions).</summary>
    ShowDetails = 1,

    /// <summary>Opens a web address in the browser.</summary>
    OpenUrl = 2,

    /// <summary>Runs a script.</summary>
    RunScript = 3,

    /// <summary>Calls a service of Home Assistant (light.toggle, scene.turn_on …).</summary>
    HomeAssistantService = 4,

    /// <summary>Reads the values again at once.</summary>
    Refresh = 5,

    /// <summary>Starts a program or opens a file.</summary>
    OpenProgram = 6,

    /// <summary>Switches an entity of Home Assistant on or off (the light, switch … of the widget, or the one named).</summary>
    ToggleEntity = 7,

    /// <summary>Opens a dashboard of Home Assistant in a window of its own (signed in with the token of the data source).</summary>
    HomeAssistantDashboard = 8,

    /// <summary>Switches the guest network of a FRITZ!Box: <see cref="WidgetAction.Target"/> "toggle" (empty too), "on" or "off".</summary>
    FritzBoxGuestNetwork = 9,
}

/// <summary>How a widget sits in the bar.</summary>
public enum WidgetStyle
{
    /// <summary>A rounded chip with a soft background.</summary>
    Chip = 0,

    /// <summary>Only icon and text, like the system's own entries.</summary>
    Plain = 1,
}

/// <summary>How the value reads: green, amber, red, grey.</summary>
public enum WidgetStatus
{
    Unknown = 0,
    Ok = 1,
    Warning = 2,
    Critical = 3,
    Error = 4,
    Paused = 5,
}

/// <summary>How a widget shows its values in the bar – it is a control, the values are bound to it.</summary>
public enum WidgetVisual
{
    /// <summary>The values side by side as text ("↓ 124 Mbit/s  ↑ 23 Mbit/s").</summary>
    Text = 0,

    /// <summary>The values on top of each other in small text (two or three lines, like a network meter).</summary>
    Stacked = 1,

    /// <summary>A curve of the last values (one line per value), the text beside it, on it or not at all.</summary>
    Graph = 2,

    /// <summary>A bar per value, on top of each other (download / upload, several drives).</summary>
    Bars = 3,

    /// <summary>A ring per value (a gauge), side by side.</summary>
    Gauge = 4,

    /// <summary>A switch (on / off) of an entity of Home Assistant or of the guest network of a FRITZ!Box – a click switches it.</summary>
    Switch = 5,

    /// <summary>The flow of energy (the energy dashboard of Home Assistant): sun, home and grid with moving dots between them, the battery.</summary>
    Flow = 6,
}

public enum GraphStyle
{
    /// <summary>A line with a soft area under it.</summary>
    Area = 0,

    /// <summary>Only the line.</summary>
    Line = 1,

    /// <summary>A column per value.</summary>
    Columns = 2,
}

/// <summary>Where the text of a curve, bar or ring goes.</summary>
public enum TextPlacement
{
    Beside = 0,

    /// <summary>On the curve / in the ring / on the bar.</summary>
    Inside = 1,

    Hidden = 2,
}

public enum ConnectionKind
{
    HomeAssistant = 0,
    UniFi = 1,
    Web = 2,

    /// <summary>A FRITZ!Box (AVM): the UPnP status without sign-in, TR-064 with a user of the box.</summary>
    FritzBox = 3,
}

public enum UniFiAuth
{
    /// <summary>A local account (user name and password).</summary>
    Password = 0,

    /// <summary>An API key of the console (header X-API-KEY).</summary>
    ApiKey = 1,
}

/// <summary>Where the bar sits on Windows.</summary>
public enum BarPlacement
{
    /// <summary>In the task bar, left of the notification area.</summary>
    TaskbarRight = 0,

    /// <summary>In the task bar, at its left end.</summary>
    TaskbarLeft = 1,

    /// <summary>A floating bar above the task bar, bottom right.</summary>
    FloatingBottomRight = 2,

    /// <summary>A floating bar at the top of the screen, in the middle.</summary>
    FloatingTop = 3,
}

public sealed record SystemSourceOptions
{
    public SystemMetric Metric { get; init; }

    /// <summary>Disk: the drive ("C:\", "/"; empty: the system drive; "*": every drive); Network: the adapter name (empty: all together).</summary>
    public string Target { get; init; } = "";
}

public sealed record HomeAssistantSourceOptions
{
    public Guid ConnectionId { get; init; }

    public HomeAssistantMode Mode { get; init; }

    /// <summary>State: the entity ("sensor.living_room_temperature"); Sum: the entities added up.</summary>
    public IReadOnlyList<string> Entities { get; init; } = [];

    /// <summary>Count: the domain ("light") and the state counted ("on").</summary>
    public string Domain { get; init; } = "light";

    public string CountedState { get; init; } = "on";

    /// <summary>State: an attribute instead of the state (empty: the state; a thermostat: "current_temperature").</summary>
    public string Attribute { get; init; } = "";

    /// <summary>Area: the name (or id) of the room in Home Assistant ("Wohnzimmer").</summary>
    public string Area { get; init; } = "";
}

public sealed record UniFiSourceOptions
{
    public Guid ConnectionId { get; init; }

    public UniFiMetric Metric { get; init; }
}

public sealed record FritzBoxSourceOptions
{
    public Guid ConnectionId { get; init; }

    public FritzBoxMetric Metric { get; init; }
}

public sealed record WebSourceOptions
{
    /// <summary>A data source of kind Web (its address is the base; header and secret come from it), or none.</summary>
    public Guid ConnectionId { get; init; }

    /// <summary>The full address, or the path below the data source ("/api/status").</summary>
    public string Url { get; init; } = "";

    /// <summary>Where the value is in the JSON answer ("data.temperature", "items[0].count"); empty: the whole answer as text.</summary>
    public string JsonPath { get; init; } = "";

    /// <summary>Without a data source: the header that carries the secret (the value stays on this device, one per widget).</summary>
    public string HeaderName { get; init; } = "";
}

public sealed record ScriptSourceOptions
{
    public ScriptShell Shell { get; init; }

    /// <summary>
    /// The script. Its output becomes the value: plain text (the first line; a number in it is the value), or JSON
    /// <c>{"text": "…", "value": 42, "unit": "…", "status": "ok|warning|critical", "icon": "…", "color": "green|#FF8800", "tooltip": "…",
    /// "details": {"…": "…"}}</c> – or several values at once: <c>{"values": [{"label": "…", "value": 1, "unit": "…"}, …]}</c>.
    /// </summary>
    public string Code { get; init; } = "";

    /// <summary>Longest run (seconds); a script that takes longer is stopped and the value shows an error.</summary>
    public int TimeoutSeconds { get; init; } = 20;
}

public sealed record PingSourceOptions
{
    public string Host { get; init; } = "1.1.1.1";
}

public sealed record ClockSourceOptions
{
    /// <summary>.NET date format ("HH:mm", "ddd dd.MM. HH:mm").</summary>
    public string Format { get; init; } = "HH:mm";

    /// <summary>An IANA / Windows time zone id (empty: this computer's).</summary>
    public string TimeZone { get; init; } = "";
}

/// <summary>
/// A value of a widget ("Wert"): where it comes from and how it reads. A widget binds one or more values – three entities of the same Home
/// Assistant, download and upload, several drives – and shows them in its <see cref="WidgetLook.Visual"/>.
/// </summary>
public sealed record WidgetValue
{
    /// <summary>The name of the value ("Download", "Wohnzimmer", "C:") – in the window, the legend and (when wanted) in the bar.</summary>
    public string Label { get; init; } = "";

    public WidgetSource Source { get; init; }

    public SystemSourceOptions System { get; init; } = new();

    public HomeAssistantSourceOptions HomeAssistant { get; init; } = new();

    public UniFiSourceOptions UniFi { get; init; } = new();

    public FritzBoxSourceOptions FritzBox { get; init; } = new();

    public WebSourceOptions Web { get; init; } = new();

    public ScriptSourceOptions Script { get; init; } = new();

    public PingSourceOptions Ping { get; init; } = new();

    public ClockSourceOptions Clock { get; init; } = new();

    public ValueLook Look { get; init; } = new();

    /// <summary>The data source it reads from (Guid.Empty: none).</summary>
    [JsonIgnore]
    public Guid ConnectionId => Source switch
    {
        WidgetSource.HomeAssistant => HomeAssistant.ConnectionId,
        WidgetSource.UniFi => UniFi.ConnectionId,
        WidgetSource.FritzBox => FritzBox.ConnectionId,
        WidgetSource.Web => Web.ConnectionId,
        _ => Guid.Empty,
    };
}

/// <summary>How one value reads.</summary>
public sealed record ValueLook
{
    /// <summary>A small icon before the value ("arrow-down", "arrow-up"); empty: none.</summary>
    public string Icon { get; init; } = "";

    /// <summary>Show the label of the value before it in the bar ("C: 63 %").</summary>
    public bool ShowLabel { get; init; }

    /// <summary>The text: {value} the value, {unit} its unit, {text} the text of a script or state, {label} the label. Empty: what fits the source.</summary>
    public string Format { get; init; } = "";

    /// <summary>An own unit instead of the source's (empty: the source's).</summary>
    public string Unit { get; init; } = "";

    /// <summary>Show the unit (%, °C, Mbit/s).</summary>
    public bool ShowUnit { get; init; } = true;

    /// <summary>Decimals of a number (-1: what fits the source).</summary>
    public int Decimals { get; init; } = -1;

    /// <summary>The colour of the value: in its text, its curve, its bar, its ring (Default: automatic – the text colour, a series colour in charts).</summary>
    public WidgetColor Color { get; init; }

    /// <summary>The bottom of the scale of bars, rings and curves (null: 0).</summary>
    public double? Min { get; init; }

    /// <summary>The top of the scale (null: by the source – 100 for percent, else the largest value seen).</summary>
    public double? Max { get; init; }

    /// <summary>From here on the value is amber (null: never).</summary>
    public double? WarningAbove { get; init; }

    /// <summary>From here on the value is red (null: never).</summary>
    public double? CriticalAbove { get; init; }

    /// <summary>Thresholds work the other way round (battery, free space: low is bad).</summary>
    public bool LowIsBad { get; init; }

    /// <summary>
    /// The width the text keeps at least, in digits (0: automatic – wide enough for the top of the scale, and never narrower while it runs):
    /// a value that goes from 9 to 10 does not push the widgets next to it.
    /// </summary>
    public int MinWidth { get; init; }

    /// <summary>The value shows in the bar (false: only in the window).</summary>
    public bool ShowInBar { get; init; } = true;
}

/// <summary>How a widget looks in the bar: its control (text, curve, bars, rings, switch), icon, label and colours.</summary>
public sealed record WidgetLook
{
    public WidgetVisual Visual { get; init; }

    /// <summary>An icon of the MatIcons sprite ("cpu", "home", "wifi" …); empty: none.</summary>
    public string Icon { get; init; } = "";

    public bool ShowIcon { get; init; } = true;

    /// <summary>A word before the values ("CPU", "HA").</summary>
    public string Label { get; init; } = "";

    /// <summary>The colour of the icon.</summary>
    public WidgetColor IconColor { get; init; } = WidgetColor.Accent;

    /// <summary>The colour of the label (Default: the text colour of the bar).</summary>
    public WidgetColor LabelColor { get; init; }

    /// <summary>The colour of the text of the values that have none of their own (Default: the text colour of the bar).</summary>
    public WidgetColor TextColor { get; init; }

    /// <summary>The background of the widget (Default: as the bar says – a soft chip or none; None: no background).</summary>
    public WidgetColor Background { get; init; }

    /// <summary>The ground of bars, rings and curves (Default: the text colour, faint).</summary>
    public WidgetColor TrackColor { get; init; }

    /// <summary>Text size in the bar (0: the size of the bar).</summary>
    public double FontSize { get; init; }

    /// <summary>The values in bold.</summary>
    public bool Bold { get; init; } = true;

    /// <summary>Tighter spacing inside the widget.</summary>
    public bool Compact { get; init; }

    /// <summary>Graph, bars, ring: where the text goes.</summary>
    public TextPlacement TextPlacement { get; init; }

    public GraphStyle GraphStyle { get; init; }

    /// <summary>The width of a curve or a bar in the bar (pixels).</summary>
    public int ChartWidth { get; init; } = 46;

    /// <summary>How many of the last values a curve shows (the window always shows all 120).</summary>
    public int GraphPoints { get; init; } = 40;

    /// <summary>The thickness of a line, a bar or a ring (pixels).</summary>
    public double Thickness { get; init; } = 1.5;

    /// <summary>Curves: one scale for all values (false: each value its own).</summary>
    public bool SharedScale { get; init; } = true;
}

/// <summary>A click or a quick action of a widget.</summary>
public sealed record WidgetAction
{
    public ActionKind Kind { get; init; }

    /// <summary>The words of a quick action button.</summary>
    public string Label { get; init; } = "";

    public string Icon { get; init; } = "";

    /// <summary>
    /// OpenUrl: the address; OpenProgram: the program or file; HomeAssistantService: "light.toggle"; HomeAssistantDashboard: the path of the
    /// dashboard ("lovelace/0", "dashboard-wohnzimmer") – empty: the overview; FritzBoxGuestNetwork: "toggle", "on" or "off".
    /// </summary>
    public string Target { get; init; } = "";

    /// <summary>HomeAssistantService / ToggleEntity: the entity it acts on (empty: the widget's); OpenProgram: the arguments.</summary>
    public string Argument { get; init; } = "";

    /// <summary>RunScript: the script (same shell rules as a script source).</summary>
    public string Code { get; init; } = "";

    public ScriptShell Shell { get; init; }

    /// <summary>
    /// Home Assistant: the data source (Guid.Empty: the one of the widget's first Home Assistant value); FritzBoxGuestNetwork: the FRITZ!Box
    /// (Guid.Empty: the one of the widget's first FRITZ!Box value).
    /// </summary>
    public Guid ConnectionId { get; init; }

    /// <summary>HomeAssistantDashboard: the size of its window (pixels).</summary>
    public int Width { get; init; } = 480;

    public int Height { get; init; } = 640;
}

/// <summary>One part of the text of a widget (a value in its own colour).</summary>
public sealed record ReadingSegment(string Text, WidgetColor Color, string Icon = "");

/// <summary>A line of the details in the widget's window ("Uptime: 12 T 4 h").</summary>
public sealed record ReadingDetail(string Label, string Value);

/// <summary>
/// An entity of Home Assistant as a value knows it – what its window needs to switch, dim or set it: the state, the brightness, the
/// temperatures and modes of a thermostat, the position of a cover. The guest network of a FRITZ!Box comes as one too
/// (<see cref="FritzBoxGuestId"/>, its ConnectionId the FRITZ!Box, state "on" / "off"): the bar and the window switch it with the same controls.
/// </summary>
public sealed record EntityState
{
    /// <summary>The "entity" of the guest network of a FRITZ!Box.</summary>
    public const string FritzBoxGuestId = "fritzbox.guest_wifi";

    /// <summary>The guest network of a FRITZ!Box (not an entity of Home Assistant).</summary>
    [JsonIgnore]
    public bool IsFritzBox => EntityId == FritzBoxGuestId;

    public Guid ConnectionId { get; init; }

    public string EntityId { get; init; } = "";

    /// <summary>light, switch, climate, cover, scene, sensor …</summary>
    [JsonIgnore]
    public string Domain => EntityId.Split('.')[0];

    public string Name { get; init; } = "";

    /// <summary>The state as Home Assistant says it ("on", "21.5", "heat").</summary>
    public string State { get; init; } = "";

    public string Unit { get; init; } = "";

    public bool IsOn => State is "on" or "open" or "opening" or "playing" or "heat" or "cool" or "heat_cool" or "auto" or "dry" or "fan_only" or "unlocked" or "home";

    public bool IsAvailable => State is not ("unavailable" or "unknown" or "");

    /// <summary>A light: its brightness 0–100 % (null: it cannot be dimmed).</summary>
    public double? Brightness { get; init; }

    public bool CanDim { get; init; }

    /// <summary>A thermostat: the temperature in the room and the one it aims at.</summary>
    public double? CurrentTemperature { get; init; }

    public double? TargetTemperature { get; init; }

    public double MinTemperature { get; init; } = 7;

    public double MaxTemperature { get; init; } = 35;

    public double TemperatureStep { get; init; } = 0.5;

    public IReadOnlyList<string> HvacModes { get; init; } = [];

    /// <summary>A cover: its position 0–100 % (null: none).</summary>
    public double? Position { get; init; }

    /// <summary>A media player: its volume 0–100 %.</summary>
    public double? Volume { get; init; }

    public string Changed { get; init; } = "";
}

/// <summary>One value as the bar shows it: its number and text, the scale of its bar / ring / curve, its colour and status.</summary>
public sealed record ValueReading
{
    /// <summary>
    /// What the value is, the same in every reading: the place of its WidgetValue ("1"), with the name of its answer when it gives several ("0:D:",
    /// a drive; "2#1", the second of a script). Its curve is kept under this – a drive that goes or a value that fails moves no other curve.
    /// </summary>
    public string Key { get; init; } = "";

    /// <summary>The place of the WidgetValue it comes from (a value "every drive" gives several readings of the same place).</summary>
    public int ValueIndex { get; init; }

    public string Label { get; init; } = "";

    public double? Number { get; init; }

    /// <summary>The value in words as the bar shows it ("124,6 Mbit/s", "an", "14:32").</summary>
    public string Text { get; init; } = "";

    public string Unit { get; init; } = "";

    /// <summary>The scale of bars, rings and curves (null Max: the largest value seen).</summary>
    public double Min { get; init; }

    public double? Max { get; init; }

    /// <summary>The colour as the widget asks for it (Default: automatic); a status colour wins in text, bars and rings.</summary>
    public WidgetColor Color { get; init; }

    public WidgetStatus Status { get; init; } = WidgetStatus.Ok;

    public string Icon { get; init; } = "";

    /// <summary>The text at the top of the scale ("100 %"): the width the bar keeps for it (empty: none known).</summary>
    public string WidestText { get; init; } = "";

    /// <summary>The width the text keeps at least, in digits (0: automatic).</summary>
    public int MinWidth { get; init; }

    public bool ShowLabel { get; init; }

    public bool ShowInBar { get; init; } = true;

    /// <summary>The value failed: why (empty: it did not).</summary>
    public string Error { get; init; } = "";

    /// <summary>The entities of Home Assistant behind the value (one, a room, the ones counted) – the window switches and sets them.</summary>
    public IReadOnlyList<EntityState> Entities { get; init; } = [];

    /// <summary>The energy dashboard of Home Assistant behind the value (its flow now and today), or null.</summary>
    public EnergyFlow? Energy { get; init; }
}

/// <summary>
/// What a widget shows at one moment: its values (with their scales and colours), its text in segments, its status, details for its window.
/// Made by the widget engine from the answers of its sources.
/// </summary>
public sealed record WidgetReading
{
    public Guid WidgetId { get; init; }

    public DateTimeOffset Time { get; init; }

    public WidgetStatus Status { get; init; }

    /// <summary>The values in the order of the widget (a value "every drive" brings one per drive).</summary>
    public IReadOnlyList<ValueReading> Values { get; init; } = [];

    /// <summary>The text in the bar, in parts with their colours ("CPU", "↓ 124,6 Mbit/s", "↑ 23,8 Mbit/s").</summary>
    public IReadOnlyList<ReadingSegment> Segments { get; init; } = [];

    /// <summary>The icon the source asked for (a script: "icon"), or empty for the widget's own.</summary>
    public string Icon { get; init; } = "";

    public string Tooltip { get; init; } = "";

    /// <summary>An error in words (no value answered).</summary>
    public string Error { get; init; } = "";

    public IReadOnlyList<ReadingDetail> Details { get; init; } = [];

    /// <summary>The first number (null: none).</summary>
    [JsonIgnore]
    public double? Value => Values.Count > 0 ? Values[0].Number : null;

    /// <summary>The second number (upload) or null.</summary>
    [JsonIgnore]
    public double? Value2 => Values.Count > 1 ? Values[1].Number : null;

    [JsonIgnore]
    public string Unit => Values.Count > 0 ? Values[0].Unit : "";

    /// <summary>The energy dashboard of Home Assistant one of the values reads (the flow the bar and the window draw), or null.</summary>
    [JsonIgnore]
    public EnergyFlow? Energy => Values.Select(value => value.Energy).FirstOrDefault(energy => energy is not null);

    /// <summary>The whole text in one line (tests, accessibility, the menu bar of macOS): the parts with a space between them.</summary>
    [JsonIgnore]
    public string Text => string.Join(" ", Segments.Select(segment => segment.Text).Where(text => text.Length > 0));
}

/// <summary>
/// An entity of Home Assistant to choose in the form ("light.kueche – Küche"): its id and friendly name, its state with unit when it was read,
/// the room (area) it is in – empty when it is in none or the rooms could not be read – and its attributes with their current values.
/// </summary>
public sealed record EntityChoice(string EntityId, string Name)
{
    /// <summary>"light" of "light.kueche".</summary>
    public string Domain => EntityId.Split('.')[0];

    public string State { get; init; } = "";

    public string Unit { get; init; } = "";

    /// <summary>The id of its area ("wohnzimmer"), empty: none.</summary>
    public string AreaId { get; init; } = "";

    /// <summary>The name of its area ("Wohnzimmer"), empty: none.</summary>
    public string Area { get; init; } = "";

    /// <summary>Its attributes by name with their values as text (friendly_name left out).</summary>
    public IReadOnlyList<EntityAttribute> Attributes { get; init; } = [];

    public override string ToString() => Name.Length > 0 && Name != EntityId ? $"{Name} ({EntityId})" : EntityId;
}

/// <summary>An attribute of an entity with its current value as text ("current_temperature", "21.5"); as a choice it reads as its name.</summary>
public sealed record EntityAttribute(string Name, string Value)
{
    public override string ToString() => Name;
}

/// <summary>What kind of thing an entity is – the filter of the picker (by its domain).</summary>
public enum EntityType
{
    Light = 0,
    Switch = 1,
    Sensor = 2,
    Climate = 3,
    Cover = 4,
    Media = 5,
    Person = 6,
    Other = 7,
}

/// <summary>A room (area) of Home Assistant with the entities in it (those of its devices included).</summary>
public sealed record RoomChoice(string Id, string Name, IReadOnlyList<EntityChoice> Entities)
{
    public override string ToString() => Name;
}

/// <summary>Entities shown under one room (empty id: those in no room, last).</summary>
public sealed record EntityGroup(string AreaId, string Name, IReadOnlyList<EntityChoice> Entities);

/// <summary>A domain of the entities present ("light") and how many there are.</summary>
public sealed record DomainChoice(string Domain, int Count)
{
    public override string ToString() => Domain;
}

/// <summary>A state seen in a domain ("on") and how many entities have it now; as a choice it reads as the state.</summary>
public sealed record StateChoice(string State, int Count)
{
    public override string ToString() => State;
}

/// <summary>
/// What the form knows of one Home Assistant: every entity with its state and room, the rooms with what is in them, and – when the rooms could
/// not be read (the template API is for administrators) – why not. Kept a while per data source.
/// </summary>
public sealed record HomeAssistantCatalog
{
    public IReadOnlyList<EntityChoice> Entities { get; init; } = [];

    public IReadOnlyList<RoomChoice> Rooms { get; init; } = [];

    /// <summary>Empty when the rooms are known; else why the picker works without them.</summary>
    public string RoomsProblem { get; init; } = "";

    public DateTimeOffset Loaded { get; init; }

    /// <summary>The entity with that id, or null.</summary>
    public EntityChoice? Find(string entityId) => Entities.FirstOrDefault(entity => string.Equals(entity.EntityId, entityId.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The room with that name or id, or null.</summary>
    public RoomChoice? FindRoom(string area) => Rooms.FirstOrDefault(room => string.Equals(room.Name, area.Trim(), StringComparison.CurrentCultureIgnoreCase))
                                                ?? Rooms.FirstOrDefault(room => string.Equals(room.Id, area.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>A template for a new widget (built in): name, words, its category and the widget it becomes.</summary>
public sealed record WidgetTemplate(string Id, string Name, string Description, string Category, string Icon, WidgetInput Widget, ConnectionKind? NeedsConnection = null);
