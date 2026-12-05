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
/// A widget of the task bar / menu bar – a control with its values bound to it: the values (<see cref="Values"/>: each with its source, three
/// entities of one Home Assistant, download and upload, several drives), how it shows them (<see cref="Look"/>: text, curve, bars, rings, a
/// switch; colours), how often they are read, what a click does and the quick actions of its window. Synced through the cloud – the same
/// widgets on every computer; whether it shows on this computer is <see cref="Platforms"/> plus the device's own choice (AppSettings.HiddenWidgets).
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

    /// <summary>The template it was made from (empty: none) – the templates page shows which are in use.</summary>
    public string TemplateId { get; init; } = "";

    /// <summary>The values it shows (at least one).</summary>
    public IReadOnlyList<WidgetValue> Values { get; init; } = [];

    public WidgetLook Look { get; init; } = new();

    /// <summary>How often the values are read (seconds).</summary>
    public int IntervalSeconds { get; init; } = 30;

    /// <summary>What a left click on the widget does.</summary>
    public WidgetAction Click { get; init; } = new() { Kind = ActionKind.ShowDetails };

    /// <summary>The buttons of the widget's window.</summary>
    public IReadOnlyList<WidgetAction> QuickActions { get; init; } = [];

    /// <summary>
    /// It came from ThixBar 0.1 (WidgetUpgrade) and was not edited here since: a computer still on 0.1 may change it further (its copy in
    /// "widgets" is followed). Once edited with values and controls it is today's, and a 0.1 copy no longer overwrites it.
    /// </summary>
    public bool Legacy { get; init; }

    /// <summary>The source of its first value (lists, filters, the icon when it has none).</summary>
    [JsonIgnore]
    public WidgetSource PrimarySource => Values.Count > 0 ? Values[0].Source : WidgetSource.System;
}

/// <summary>What the widget form sends (the business layer checks it).</summary>
public sealed record WidgetInput
{
    public string Name { get; init; } = "";

    public string Description { get; init; } = "";

    public bool IsEnabled { get; init; } = true;

    public WidgetPlatforms Platforms { get; init; } = WidgetPlatforms.All;

    public string TemplateId { get; init; } = "";

    public IReadOnlyList<WidgetValue> Values { get; init; } = [];

    public WidgetLook Look { get; init; } = new();

    public int IntervalSeconds { get; init; } = 30;

    public WidgetAction Click { get; init; } = new() { Kind = ActionKind.ShowDetails };

    public IReadOnlyList<WidgetAction> QuickActions { get; init; } = [];

    /// <summary>The secret header value of the web values without a data source (kept on this device only, never in the record).</summary>
    public string WebSecret { get; init; } = "";
}

/// <summary>
/// A data source ("Datenquelle"): a Home Assistant, a UniFi controller, a FRITZ!Box or a web service several widgets read from. Synced (address, user,
/// options); the token / password / API key stays on each device (SecretService) and has to be entered once per computer.
/// </summary>
public sealed record Connection : BarEntity
{
    public string Name { get; init; } = "";

    public ConnectionKind Kind { get; init; }

    /// <summary>The address (https://homeassistant.local:8123, https://192.168.1.1, http://fritz.box, https://api.example.com).</summary>
    public string Url { get; init; } = "";

    /// <summary>UniFi: the user of a local account (empty with an API key); FRITZ!Box: the FRITZ!Box user (empty: without sign-in).</summary>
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
