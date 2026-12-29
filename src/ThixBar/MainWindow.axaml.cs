using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MatDesktop;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;
using ThixBar.Core.Platform;
using ThixBar.Pages;

namespace ThixBar;

/// <summary>
/// The main window: Widgets, Vorlagen, Datenquellen, Darstellung, the settings and About in one window (DESK-03/04). The middle of the title bar
/// shows how many widgets run and pauses / resumes them. Closing the window only hides it: ThixBar keeps running with its bar and in the tray /
/// menu bar. Keys: Ctrl/Cmd+1 … 4 the sections, +N a new widget, +, settings, +B fold the menu, F5 refresh.
/// </summary>
public partial class MainWindow : MatWindow
{
    private readonly Lazy<WidgetsPage> _widgets = new(() => new WidgetsPage());
    private readonly Lazy<TemplatesPage> _templates = new(() => new TemplatesPage());
    private readonly Lazy<ConnectionsPage> _connections = new(() => new ConnectionsPage());
    private readonly Lazy<BarPage> _bar = new(() => new BarPage());
    private readonly Lazy<SettingsPage> _settings = new(() => new SettingsPage());
    private readonly Lazy<AboutPage> _about = new(() => new AboutPage());
    private readonly MatNavItem _navWidgets;
    private readonly MatNavItem _navTemplates;
    private readonly MatNavItem _navConnections;
    private readonly MatNavItem _navBar;
    private readonly MatNavItem _navSettings;

    public MainWindow()
    {
        InitializeComponent();
        UseOwnTitleBar();
        var settings = SettingsService.Get();
        // where it was; outside the screens connected now centred in its default size, maximised again on its screen (MatDesktop)
        var defaults = new AppSettings();
        RestorePlacement(
            new MatWindowPlacement(settings.WindowX, settings.WindowY, settings.WindowWidth, settings.WindowHeight, MatWindowPlacement.ParseMode(settings.WindowMode)),
            new Size(defaults.WindowWidth, defaults.WindowHeight));

        TitleBar.Logo = Ui.Logo;
        TitleBar.CloseRequested += (_, e) =>
        {
            e.Handled = true;
            CloseToTrayOrExit();
        };

        var command = Ui.CommandKey.Name;
        _navWidgets = new MatNavItem("layers", "Widgets", $"{command}+1");
        _navTemplates = new MatNavItem("template", T("Vorlagen", "Templates"), $"{command}+2");
        _navConnections = new MatNavItem("database", T("Datenquellen", "Data sources"), $"{command}+3");
        _navBar = new MatNavItem("palette", T("Darstellung", "Display"), $"{command}+4");
        _navSettings = new MatNavItem("settings", T("Einstellungen", "Settings"), $"{command}+,");
        Sidebar.Items.AddRange([_navWidgets, _navTemplates, _navConnections, _navBar]);
        Sidebar.Settings = _navSettings;
        Sidebar.Version = AppInfo.Version;
        Sidebar.Channel = AppInfo.Channel;
        Sidebar.TitleBar = TitleBar;
        Sidebar.IsFolded = settings.IsSidebarCollapsed;
        Sidebar.FoldShortcut = $"{command}+B";
        Sidebar.ItemInvoked += (_, item) => OnNavInvoked(item);
        Sidebar.AboutRequested += (_, _) => ShowAbout();
        Sidebar.UpdateRequested += (_, _) => ShowAbout();
        Sidebar.FoldChanged += (_, folded) =>
        {
            SettingsService.Remember(current => current with { IsSidebarCollapsed = folded });
            ApplySidebar();
        };
        AddToMenuFoot();

        StatusButton.Click += (_, _) => WidgetEngine.SetPaused(!WidgetEngine.IsPaused);
        PlacementChanged += (_, placement) => SettingsService.Remember(current => current with
        {
            WindowX = placement.X,
            WindowY = placement.Y,
            WindowWidth = placement.Width,
            WindowHeight = placement.Height,
            WindowMode = placement.Mode.ToString(),
        });

        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, _) => LastActivity = DateTime.UtcNow, RoutingStrategies.Tunnel, handledEventsToo: true);
        UpdateCoordinator.Checked += (_, _) => Ui.Post(ApplySidebar);
        SyncService.StatusChanged += (_, _) => Ui.Post(RefreshCloudStatus);
        SettingsService.Changed += (_, _) => Ui.Post(() =>
        {
            RefreshCloudStatus();
            RefreshStatus();
        });
        WidgetEngine.WidgetsChanged += (_, _) => Ui.Post(RefreshStatus);
        WidgetEngine.PausedChanged += (_, _) => Ui.Post(RefreshStatus);
        ApplySidebar();
        RefreshStatus();
        ShowWidgets();
    }

    /// <summary>Set by App when the application ends: then the window really closes.</summary>
    public bool IsExiting { get; set; }

    /// <summary>When the window was last typed or clicked in (a full auto update waits while it is in use).</summary>
    public DateTime LastActivity { get; private set; } = DateTime.MinValue;

    public bool IsSidebarCollapsed => Sidebar.IsFolded;

    public Button SidebarToggle => Sidebar.FoldButton;

    /// <summary>The version at the foot of the menu (<c>Version 1.0.0 · release</c>, SETUP-07): it opens About.</summary>
    public Button VersionButton => Sidebar.VersionButton;

    public TextBlock CloudText { get; private set; } = null!;

    /// <summary>The words in the middle of the title bar (tests).</summary>
    public string StatusLine => StatusText.Text ?? "";

    public Button PauseButton => StatusButton;

    public WidgetsPage WidgetsPage => _widgets.Value;

    public TemplatesPage TemplatesPage => _templates.Value;

    public ConnectionsPage ConnectionsPage => _connections.Value;

    public BarPage BarPage => _bar.Value;

    public SettingsPage SettingsPage => _settings.Value;

    public object? CurrentPage => PageHost.Content;

    private Button CloudStatus { get; set; } = null!;

    private Ellipse CloudDot { get; set; } = null!;

    public void ToggleSidebar() => Sidebar.IsFolded = !Sidebar.IsFolded;

    /// <summary>Tray, second start, Dock: show the window in front.</summary>
    public void ShowFromTray()
    {
        var wasHidden = !IsVisible;
        TrayBehavior.ApplyDock(windowShown: true);
        Show();
        if (wasHidden && PageHost.Content is IBarPage page)
        {
            page.Refresh();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        WindowActivation.BringToFront(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
    }

    public void ShowWidgets() => Select(_navWidgets, _widgets.Value);

    /// <summary>The form of a widget (from the bar's "Bearbeiten").</summary>
    public void ShowWidget(Guid id)
    {
        Select(_navWidgets, _widgets.Value);
        if (WidgetService.Get(id) is { } widget)
        {
            _widgets.Value.ShowEdit(widget);
        }
    }

    /// <summary>The form of a new widget, filled from a template (or empty).</summary>
    public void ShowNewWidget(WidgetInput input)
    {
        Select(_navWidgets, _widgets.Value);
        _widgets.Value.ShowNew(input);
    }

    public void ShowTemplates() => Select(_navTemplates, _templates.Value);

    public void ShowConnections() => Select(_navConnections, _connections.Value);

    /// <summary>The form of a new data source of a kind (from a widget that needs one).</summary>
    public void ShowNewConnection(ConnectionKind kind)
    {
        Select(_navConnections, _connections.Value);
        _connections.Value.ShowNew(kind);
    }

    public void ShowBar() => Select(_navBar, _bar.Value);

    public void ShowSettings(string? tab = null)
    {
        Select(_navSettings, _settings.Value);
        if (tab is not null)
        {
            _settings.Value.SelectTab(tab);
        }
    }

    public void ShowAbout()
    {
        Sidebar.Select(null);
        PageHost.Content = _about.Value;
    }

    /// <summary>The person closes the window. Not so when ThixBar ends, and when the system logs off or restarts: a window that stays open would refuse that for the whole computer.</summary>
    internal static bool HidesInsteadOfClosing(WindowCloseReason reason, bool isExiting) =>
        !isExiting && reason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown);

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // The X (and Alt+F4) only hides: ThixBar keeps running with its bar and in the tray / menu bar – unless "Anwendung ins Tray
        // minimieren" is off: then it ends.
        if (HidesInsteadOfClosing(e.CloseReason, IsExiting))
        {
            e.Cancel = true;
            CloseToTrayOrExit();
        }

        base.OnClosing(e);
    }

    /// <summary>
    /// Raised when closing the window should end ThixBar ("Anwendung ins Tray minimieren" is off); App ends it. Tests listen here instead of
    /// ending the test host.
    /// </summary>
    public event EventHandler? ExitRequested;

    /// <summary>The X, Alt+F4 and Cmd+W: into the tray when "Anwendung ins Tray minimieren" is on (macOS: out of the Dock as well), else ThixBar ends.</summary>
    public void CloseToTrayOrExit()
    {
        if (!TrayBehavior.MinimizeToTray)
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        Hide();
        TrayBehavior.ApplyDock(windowShown: false);
    }

    private void Select(MatNavItem item, Control page)
    {
        Sidebar.Select(item);
        PageHost.Content = page;
        if (page is IBarPage barPage)
        {
            barPage.Refresh();
        }
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        LastActivity = DateTime.UtcNow;
        if (e.Key == Key.F5 && PageHost.Content is IBarPage page)
        {
            e.Handled = true;
            page.Refresh();
            return;
        }

        if (!e.KeyModifiers.HasFlag(Ui.CommandKey.Modifier))
        {
            return;
        }

        Action? show = e.Key switch
        {
            Key.D1 => ShowWidgets,
            Key.D2 => ShowTemplates,
            Key.D3 => ShowConnections,
            Key.D4 => ShowBar,
            Key.N when !AccessPolicy.IsConfigurationLocked => ShowTemplates,
            Key.OemComma => () => ShowSettings(),
            Key.B when !e.KeyModifiers.HasFlag(KeyModifiers.Shift) => ToggleSidebar,
            _ => null,
        };
        if (show is not null)
        {
            e.Handled = true;
            show();
        }
    }

    private void OnNavInvoked(MatNavItem item)
    {
        if (item == _navSettings)
        {
            ShowSettings();
        }
        else if (item == _navTemplates)
        {
            ShowTemplates();
        }
        else if (item == _navConnections)
        {
            ShowConnections();
        }
        else if (item == _navBar)
        {
            ShowBar();
        }
        else
        {
            ShowWidgets();
        }
    }

    // ---- The middle of the title bar ------------------------------------------------------------------------------------

    /// <summary>"7 Widgets aktiv" with the pause button, or "Pausiert – fortsetzen".</summary>
    private void RefreshStatus()
    {
        var count = WidgetEngine.Widgets.Count;
        var shown = SettingsService.Get().ShowBar;
        StatusIcon.Icon = WidgetEngine.IsPaused ? "play" : "pause";
        StatusText.Text = WidgetEngine.IsPaused ? T("Pausiert – fortsetzen", "Paused – resume")
            : !shown ? F("{0} · ausgeblendet", "{0} · hidden", Texts.Count(count, "Widget", "widget", "Widgets", "widgets"))
            : count == 0 ? T("Noch keine Widgets", "No widgets yet") : F("{0} aktiv", "{0} active", Texts.Count(count, "Widget", "widget", "Widgets", "widgets"));
        ToolTip.SetTip(StatusButton, WidgetEngine.IsPaused
            ? T("Alle Widgets wieder aktualisieren", "Refresh all widgets again")
            : T("Alle Widgets anhalten (die Werte bleiben stehen)", "Pause all widgets (the values stay as they are)"));
        AutomationProperties.SetName(StatusButton, WidgetEngine.IsPaused ? T("Widgets fortsetzen", "Resume widgets") : T("Widgets pausieren", "Pause widgets"));
        Title = "ThixBar";
    }

    // ---- The foot of the menu ---------------------------------------------------------------------------------------------

    /// <summary>The cloud state at the foot of the menu (above the version); a waiting update is MatNav's own link.</summary>
    private void AddToMenuFoot()
    {
        CloudDot = new Ellipse { Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -2, -1) };
        CloudText = new TextBlock { FontSize = MatTokens.Type.FsSm, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 };
        CloudStatus = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 0),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 9,
                Children = { new Panel { Children = { new MatIcon { Icon = "cloud", Size = 18 }, CloudDot } }, CloudText },
            },
        }.Themed("MatButton.Ghost");
        CloudStatus.Click += (_, _) => ShowSettings(SettingsPage.CloudTab);
        Sidebar.Foot = new StackPanel { Spacing = 10, Margin = new Thickness(0, 12, 0, 10), Children = { CloudStatus } };
    }

    private void ApplySidebar()
    {
        var folded = IsSidebarCollapsed;
        CloudText.IsVisible = !folded;
        CloudStatus.HorizontalContentAlignment = folded ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        Sidebar.UpdateVersion = UpdateService.LastResult is { IsUpdateAvailable: true, Manifest: { } manifest } ? manifest.Version : null;
        RefreshCloudStatus();
    }

    private void RefreshCloudStatus()
    {
        var cloud = SettingsService.Get().Cloud;
        var status = SyncService.Status;
        (CloudText.Text, var dot) = status.State switch
        {
            CloudState.Online => (F("Synchronisiert · {0}", "Synced · {0}", cloud.UserName), "Mat.Success"),
            CloudState.Syncing => (T("Synchronisiere …", "Syncing …"), "Mat.Accent"),
            CloudState.Connecting => (T("Verbinde …", "Connecting …"), "Mat.Accent"),
            CloudState.Offline => (T("Cloud nicht erreichbar", "Cloud not reachable"), "Mat.Warning"),
            CloudState.SignedOut => (T("Abgemeldet – neu anmelden", "Signed out – sign in again"), "Mat.Danger"),
            _ => cloud.IsConnected ? (T("Cloud verbunden", "Cloud connected"), "Mat.Success") : (T("Mit MatCloud verbinden", "Connect to MatCloud"), (string?)null),
        };
        CloudDot.IsVisible = dot is not null;
        if (dot is not null)
        {
            CloudDot.Use(Shape.FillProperty, dot);
        }

        var tip = status.LastSync is { } last ? F("{0} (zuletzt {1:HH:mm:ss})", "{0} (last {1:HH:mm:ss})", status.Message, last) : status.Message;
        ToolTip.SetTip(CloudStatus, IsSidebarCollapsed ? $"{CloudText.Text}\n{tip}" : tip);
        AutomationProperties.SetName(CloudStatus, CloudText.Text);
    }
}

/// <summary>A page of the window: shown again (switching to it, F5, back from the tray) it reads what it shows anew.</summary>
public interface IBarPage
{
    void Refresh();
}
