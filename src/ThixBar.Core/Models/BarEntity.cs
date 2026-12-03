using System.Text.Json.Serialization;

namespace ThixBar.Core.Models;

/// <summary>Whether a row still has to go to the cloud.</summary>
public enum SyncState
{
    Synced = 0,
    Pending = 1,

    /// <summary>The cloud refused it (or the kind never goes there): it stays on this computer only.</summary>
    LocalOnly = 2,
}

/// <summary>
/// Everything ThixBar keeps of its own (widgets, data sources): one row in the store (BarStore) and one item in the general sync of MatCloud.
/// The JSON of a record is what the store keeps and what the cloud gets; <see cref="SyncState"/> is local only. Secrets never live in a
/// record: they stay on the device (<see cref="Business.SecretService"/>).
/// </summary>
public abstract record BarEntity
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public DateTimeOffset CreateDate { get; init; }

    /// <summary>The last change (the cloud: the last writer wins by this).</summary>
    public DateTimeOffset UpdateDate { get; init; }

    [JsonIgnore]
    public SyncState SyncState { get; init; }
}

/// <summary>
/// A widget of the task bar / menu bar: where its value comes from (<see cref="Source"/> and the settings of that source), how it looks, how
/// often it is read, what a click does and the quick actions of its window. Synced through the cloud – the same widgets on every computer;
/// whether it shows on this computer is <see cref="Platforms"/> plus the device's own choice (AppSettings.HiddenWidgets).
/// </summary>
public sealed record Widget : BarEntity
{
    public string Name { get; init; } = "";

    public string Description { get; init; } = "";

    /// <summary>On (read and shown) or paused.</summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>The place in the bar (smaller first).</summary>
    public int Position { get; init; }

    /// <summary>The systems it shows on (a PowerShell script only makes sense on Windows).</summary>
    public WidgetPlatforms Platforms { get; init; } = WidgetPlatforms.All;

    public WidgetSource Source { get; init; }

    /// <summary>The template it was made from (empty: none) – the templates page shows which are in use.</summary>
    public string TemplateId { get; init; } = "";

    public SystemSourceOptions System { get; init; } = new();

    public HomeAssistantSourceOptions HomeAssistant { get; init; } = new();

    public UniFiSourceOptions UniFi { get; init; } = new();

    public WebSourceOptions Web { get; init; } = new();

    public ScriptSourceOptions Script { get; init; } = new();

    public PingSourceOptions Ping { get; init; } = new();

    public ClockSourceOptions Clock { get; init; } = new();

    public WidgetLook Look { get; init; } = new();

    /// <summary>How often the value is read (seconds).</summary>
    public int IntervalSeconds { get; init; } = 30;

    /// <summary>What a left click on the widget does.</summary>
    public WidgetAction Click { get; init; } = new() { Kind = ActionKind.ShowDetails };

    /// <summary>The buttons of the widget's window.</summary>
    public IReadOnlyList<WidgetAction> QuickActions { get; init; } = [];
}

/// <summary>What the widget form sends (the business layer checks it).</summary>
public sealed record WidgetInput
{
    public string Name { get; init; } = "";

    public string Description { get; init; } = "";

    public bool IsEnabled { get; init; } = true;

    public WidgetPlatforms Platforms { get; init; } = WidgetPlatforms.All;

    public WidgetSource Source { get; init; }

    public string TemplateId { get; init; } = "";

    public SystemSourceOptions System { get; init; } = new();

    public HomeAssistantSourceOptions HomeAssistant { get; init; } = new();

    public UniFiSourceOptions UniFi { get; init; } = new();

    public WebSourceOptions Web { get; init; } = new();

    public ScriptSourceOptions Script { get; init; } = new();

    public PingSourceOptions Ping { get; init; } = new();

    public ClockSourceOptions Clock { get; init; } = new();

    public WidgetLook Look { get; init; } = new();

    public int IntervalSeconds { get; init; } = 30;

    public WidgetAction Click { get; init; } = new() { Kind = ActionKind.ShowDetails };

    public IReadOnlyList<WidgetAction> QuickActions { get; init; } = [];

    /// <summary>The secret header value of a web source (kept on this device only, never in the record).</summary>
    public string WebSecret { get; init; } = "";
}

/// <summary>
/// A data source ("Datenquelle"): a Home Assistant, a UniFi controller or a web service several widgets read from. Synced (address, user,
/// options); the token / password / API key stays on each device (SecretService) and has to be entered once per computer.
/// </summary>
public sealed record Connection : BarEntity
{
    public string Name { get; init; } = "";

    public ConnectionKind Kind { get; init; }

    /// <summary>The address (https://homeassistant.local:8123, https://192.168.1.1, https://api.example.com).</summary>
    public string Url { get; init; } = "";

    /// <summary>UniFi: the user of a local account (empty with an API key).</summary>
    public string UserName { get; init; } = "";

    /// <summary>UniFi: the site ("default").</summary>
    public string Site { get; init; } = "default";

    /// <summary>UniFi: the way of signing in.</summary>
    public UniFiAuth UniFiAuth { get; init; } = UniFiAuth.Password;

    /// <summary>UniFi OS console (UDM, UCG, Cloud Key Gen2+: /proxy/network) or a classic Network application (port 8443).</summary>
    public bool IsUniFiOs { get; init; } = true;

    /// <summary>Web: the header that carries the secret ("Authorization", "X-API-Key"); empty: none.</summary>
    public string HeaderName { get; init; } = "";

    /// <summary>Accept a self-signed certificate (usual for consoles in the home network).</summary>
    public bool AllowInvalidCertificate { get; init; }

    /// <summary>A secret is stored on this device (not part of the synced record).</summary>
    [JsonIgnore]
    public bool HasSecret { get; init; }
}

/// <summary>What the data source form sends.</summary>
public sealed record ConnectionInput
{
    public string Name { get; init; } = "";

    public ConnectionKind Kind { get; init; }

    public string Url { get; init; } = "";

    public string UserName { get; init; } = "";

    public string Site { get; init; } = "default";

    public UniFiAuth UniFiAuth { get; init; } = UniFiAuth.Password;

    public bool IsUniFiOs { get; init; } = true;

    public string HeaderName { get; init; } = "";

    public bool AllowInvalidCertificate { get; init; }

    /// <summary>The token, password or API key; empty on an update keeps the stored one (unless <see cref="ForgetSecret"/>).</summary>
    public string Secret { get; init; } = "";

    public bool ForgetSecret { get; init; }
}
