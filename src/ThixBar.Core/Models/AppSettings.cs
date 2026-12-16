namespace ThixBar.Core.Models;

public enum ThemeChoice
{
    System = 0,
    Light = 1,
    Dark = 2,
}

/// <summary>The settings of this computer (settings.json). Only <see cref="Business.SettingsService"/> writes them.</summary>
public sealed record AppSettings
{
    public ThemeChoice Theme { get; init; } = ThemeChoice.System;

    /// <summary>The language of the program: <c>de</c>, <c>en</c> or null (the system decides). It takes effect at the next start (MatDesktop's MatLanguage).</summary>
    public string? Language { get; init; }

    // ---- The bar ------------------------------------------------------------------------------------------------

    /// <summary>The widgets are shown (task bar / menu bar). Off: ThixBar only keeps its tray icon.</summary>
    public bool ShowBar { get; init; } = true;

    /// <summary>Windows: where the bar sits.</summary>
    public BarPlacement Placement { get; init; } = BarPlacement.TaskbarRight;

    /// <summary>Windows: extra distance (px) from the notification area or the left end of the task bar.</summary>
    public int PlacementOffset { get; init; }

    /// <summary>How the widgets look (chips or plain text).</summary>
    public WidgetStyle Style { get; init; } = WidgetStyle.Chip;

    /// <summary>The text size in the bar (points).</summary>
    public double FontSize { get; init; } = 12;

    /// <summary>Space between two widgets (px).</summary>
    public double Spacing { get; init; } = 6;

    /// <summary>Hide the bar while a program runs in full screen (games, presentations, videos).</summary>
    public bool HideInFullScreen { get; init; } = true;

    /// <summary>macOS: every widget is an entry of its own in the menu bar (off: one floating bar like on Windows).</summary>
    public bool UseMenuBar { get; init; } = true;

    /// <summary>A notification when a widget turns red (a threshold crossed, a source failing).</summary>
    public bool NotifyOnCritical { get; init; } = true;

    /// <summary>The widgets this computer does not show (synced widgets the person does not want here).</summary>
    public IReadOnlyList<Guid> HiddenWidgets { get; init; } = [];

    /// <summary>
    /// The scripts this computer may run: owner id + ":" + the SHA-256 of the code. A script written here is trusted at once; a script that came from
    /// the cloud runs only after it was allowed on this computer (it could come from any device of the account).
    /// </summary>
    public IReadOnlyList<string> TrustedScripts { get; init; } = [];

    // ---- Updates --------------------------------------------------------------------------------------------------

    public bool CheckForUpdates { get; init; } = true;

    /// <summary>Full auto update: install new versions without asking (on by default, the setup offers it).</summary>
    public bool InstallUpdatesAutomatically { get; init; } = true;

    /// <summary>
    /// "Anwendung ins Tray minimieren" (installer.json, Einstellungen › Allgemein): on, the icon in the tray (macOS: the menu bar, in the Dock
    /// only while the window is open) and closing the window only hides it; off, no tray icon, closing the window ends ThixBar and a start
    /// in the background shows the window. On by default: ThixBar lives in the task bar.
    /// </summary>
    public bool MinimizeToTray { get; init; } = true;

    // ---- Remembered -----------------------------------------------------------------------------------------------

    /// <summary>The normal size of the main window (device-independent pixels; also while it is maximised: the size it goes back to).</summary>
    public double WindowWidth { get; init; } = 1180;

    public double WindowHeight { get; init; } = 820;

    /// <summary>
    /// Where the main window was: its top left corner in the units of the desktop (MatDesktop's MatWindowPlacement), null when it was never
    /// placed (it starts centred). At the start MatDesktop checks it against the screens connected now.
    /// </summary>
    public int? WindowX { get; init; }

    public int? WindowY { get; init; }

    /// <summary>How the main window was shown: Normal, Maximized or FullScreen (MatWindowMode; it starts so again).</summary>
    public string WindowMode { get; init; } = "Normal";

    /// <summary>The menu at the left of the main window is folded to its icons.</summary>
    public bool IsSidebarCollapsed { get; init; }

    /// <summary>The secrets of this device (tokens, passwords and API keys of the data sources), protected for this user (Windows DPAPI; macOS: the Keychain, here empty).</summary>
    public IReadOnlyDictionary<string, string> ProtectedSecrets { get; init; } = new Dictionary<string, string>();

    public CloudSettings Cloud { get; init; } = new();
}

/// <summary>The connection to MatCloud. The device token is stored protected (DPAPI / Keychain), not in here.</summary>
public sealed record CloudSettings
{
    /// <summary>The address of the cloud, e.g. https://cloud.example.com. Empty = not connected.</summary>
    public string ServerUrl { get; init; } = "";

    public string UserName { get; init; } = "";

    public string DisplayName { get; init; } = "";

    public string DeviceName { get; init; } = "";

    public long DeviceId { get; init; }

    /// <summary>The highest revision of the account this computer has applied.</summary>
    public long LastRevision { get; init; }

    /// <summary>The format of the items this computer read until now (0 or 1: ThixBar 0.1, which did not know "widgets2").</summary>
    public int SyncFormat { get; init; }

    /// <summary>Widgets with values in "widgets2" (since the controls of December 2026).</summary>
    public const int CurrentSyncFormat = 2;

    /// <summary>The device token, protected for this user (Windows DPAPI); on macOS it lives in the Keychain.</summary>
    public string ProtectedToken { get; init; } = "";

    public bool IsConnected => ServerUrl.Length > 0 && DeviceId > 0;
}
