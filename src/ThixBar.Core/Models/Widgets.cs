using System.Text.Json.Serialization;

namespace ThixBar.Core.Models;

/// <summary>Where the value of a widget comes from.</summary>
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
    Network = 3,
    Disk = 4,
    Battery = 5,
    Uptime = 6,
}

public enum HomeAssistantMode
{
    /// <summary>The state of one entity (a sensor: 21,5 °C, a light: an).</summary>
    State = 0,

    /// <summary>How many entities of a domain have a state ("8 Lichter an").</summary>
    Count = 1,

    /// <summary>The sum of the states of several entities (power of several plugs).</summary>
    Sum = 2,
}

public enum UniFiMetric
{
    /// <summary>Download and upload of the WAN (Mbit/s).</summary>
    WanThroughput = 0,

    /// <summary>The clients in the network (Wi-Fi and wired).</summary>
    Clients = 1,

    /// <summary>WAN status with latency and uptime.</summary>
    WanStatus = 2,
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

    /// <summary>Opens the widget's window (values, chart, quick actions).</summary>
    ShowDetails = 1,

    /// <summary>Opens a web address in the browser.</summary>
    OpenUrl = 2,

    /// <summary>Runs a script.</summary>
    RunScript = 3,

    /// <summary>Calls a service of Home Assistant (light.toggle, scene.turn_on …).</summary>
    HomeAssistantService = 4,

    /// <summary>Reads the value again at once.</summary>
    Refresh = 5,

    /// <summary>Starts a program or opens a file.</summary>
    OpenProgram = 6,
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

/// <summary>A colour of a widget part: from the theme (readable in light and dark task bars) – never a free value.</summary>
public enum WidgetColor
{
    /// <summary>The text colour of the bar.</summary>
    Default = 0,
    Accent = 1,
    Green = 2,
    Blue = 3,
    Amber = 4,
    Red = 5,
    Violet = 6,
    Teal = 7,
    Pink = 8,
    Muted = 9,
}

public enum ConnectionKind
{
    HomeAssistant = 0,
    UniFi = 1,
    Web = 2,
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

    /// <summary>Disk: the drive ("C:\", "/"); Network: the adapter name (empty: all together).</summary>
    public string Target { get; init; } = "";
}

public sealed record HomeAssistantSourceOptions
{
    public Guid ConnectionId { get; init; }

    public HomeAssistantMode Mode { get; init; }

    /// <summary>State / Sum: the entities ("sensor.living_room_temperature"), one per line.</summary>
    public IReadOnlyList<string> Entities { get; init; } = [];

    /// <summary>Count: the domain ("light") and the state counted ("on").</summary>
    public string Domain { get; init; } = "light";

    public string CountedState { get; init; } = "on";

    /// <summary>State: an attribute instead of the state (empty: the state).</summary>
    public string Attribute { get; init; } = "";
}

public sealed record UniFiSourceOptions
{
    public Guid ConnectionId { get; init; }

    public UniFiMetric Metric { get; init; }
}

public sealed record WebSourceOptions
{
    /// <summary>A data source of kind Web (its address is the base; header and secret come from it), or none.</summary>
    public Guid ConnectionId { get; init; }

    /// <summary>The full address, or the path below the data source ("/api/status").</summary>
    public string Url { get; init; } = "";

    /// <summary>Where the value is in the JSON answer ("data.temperature", "items[0].count"); empty: the whole answer as text.</summary>
    public string JsonPath { get; init; } = "";

    /// <summary>A second value from the same answer (shown after the first, e.g. upload after download); empty: none.</summary>
    public string SecondJsonPath { get; init; } = "";

    /// <summary>Without a data source: the header that carries the secret (the value stays on this device).</summary>
    public string HeaderName { get; init; } = "";
}

public sealed record ScriptSourceOptions
{
    public ScriptShell Shell { get; init; }

    /// <summary>
    /// The script. Its output becomes the widget: plain text (the first line; a number in it is the value), or JSON
    /// <c>{"text": "…", "value": 42, "status": "ok|warning|critical", "icon": "…", "color": "green", "tooltip": "…", "details": {"…": "…"}}</c>.
    /// </summary>
    public string Code { get; init; } = "";

    /// <summary>Longest run (seconds); a script that takes longer is stopped and the widget shows an error.</summary>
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

/// <summary>How a widget looks in the bar.</summary>
public sealed record WidgetLook
{
    /// <summary>An icon of the MatIcons sprite ("cpu", "home", "wifi" …); empty: none.</summary>
    public string Icon { get; init; } = "";

    public bool ShowIcon { get; init; } = true;

    /// <summary>A word before the value ("CPU", "HA:").</summary>
    public string Label { get; init; } = "";

    /// <summary>
    /// The text: {value} the value, {value2} the second one, {unit} its unit, {text} the text of a script or state, {label} the label.
    /// Empty: what fits the source.
    /// </summary>
    public string Format { get; init; } = "";

    /// <summary>Show the unit (%, °C, Mbit/s).</summary>
    public bool ShowUnit { get; init; } = true;

    /// <summary>Decimals of a number (-1: what fits the source).</summary>
    public int Decimals { get; init; } = -1;

    /// <summary>The colour of the icon.</summary>
    public WidgetColor IconColor { get; init; } = WidgetColor.Accent;

    /// <summary>The colour of the value (Default: the text colour of the bar; the status colour wins when a threshold is crossed).</summary>
    public WidgetColor ValueColor { get; init; } = WidgetColor.Default;

    /// <summary>The colour of the second value (upload).</summary>
    public WidgetColor SecondColor { get; init; } = WidgetColor.Blue;

    /// <summary>From here on the value is amber (null: never).</summary>
    public double? WarningAbove { get; init; }

    /// <summary>From here on the value is red (null: never).</summary>
    public double? CriticalAbove { get; init; }

    /// <summary>Thresholds work the other way round (battery, free space: low is bad).</summary>
    public bool LowIsBad { get; init; }

    /// <summary>A small curve of the last values next to the text.</summary>
    public bool ShowSparkline { get; init; }

    /// <summary>Tighter spacing inside the widget.</summary>
    public bool Compact { get; init; }
}

/// <summary>A click or a quick action of a widget.</summary>
public sealed record WidgetAction
{
    public ActionKind Kind { get; init; }

    /// <summary>The words of a quick action button.</summary>
    public string Label { get; init; } = "";

    public string Icon { get; init; } = "";

    /// <summary>OpenUrl: the address; OpenProgram: the program or file; HomeAssistantService: "light.toggle".</summary>
    public string Target { get; init; } = "";

    /// <summary>HomeAssistantService: the entity it acts on; OpenProgram: the arguments.</summary>
    public string Argument { get; init; } = "";

    /// <summary>RunScript: the script (same shell rules as a script source).</summary>
    public string Code { get; init; } = "";

    public ScriptShell Shell { get; init; }
}

/// <summary>One part of the text of a widget (a value in its own colour).</summary>
public sealed record ReadingSegment(string Text, WidgetColor Color, string Icon = "");

/// <summary>A line of the details in the widget's window ("Uptime: 12 T 4 h").</summary>
public sealed record ReadingDetail(string Label, string Value);

/// <summary>
/// What a widget shows at one moment: its text (in segments with their colours), the numbers behind it (for the curve and the thresholds), its
/// status, details for its window. Made by the widget engine from the answer of its source.
/// </summary>
public sealed record WidgetReading
{
    public Guid WidgetId { get; init; }

    public DateTimeOffset Time { get; init; }

    public WidgetStatus Status { get; init; }

    /// <summary>The text in the bar, in parts with their colours ("↓ 124,6 Mbit/s", "↑ 23,8 Mbit/s").</summary>
    public IReadOnlyList<ReadingSegment> Segments { get; init; } = [];

    /// <summary>The first number (null: none); the curve and the thresholds use it.</summary>
    public double? Value { get; init; }

    /// <summary>The second number (upload) or null.</summary>
    public double? Value2 { get; init; }

    public string Unit { get; init; } = "";

    /// <summary>The icon the source asked for (a script: "icon"), or empty for the widget's own.</summary>
    public string Icon { get; init; } = "";

    public string Tooltip { get; init; } = "";

    /// <summary>An error in words (the source did not answer, the script failed).</summary>
    public string Error { get; init; } = "";

    public IReadOnlyList<ReadingDetail> Details { get; init; } = [];

    /// <summary>The whole text in one line (tests, accessibility, the menu bar of macOS): the parts with a space between them.</summary>
    [JsonIgnore]
    public string Text => string.Join(" ", Segments.Select(segment => segment.Text).Where(text => text.Length > 0));
}

/// <summary>A template for a new widget (built in): name, words, its category and the widget it becomes.</summary>
public sealed record WidgetTemplate(string Id, string Name, string Description, string Category, string Icon, WidgetInput Widget, ConnectionKind? NeedsConnection = null);
