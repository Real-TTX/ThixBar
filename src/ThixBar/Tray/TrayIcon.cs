using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MatDesktop;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Tray;

/// <summary>
/// The icon in the notification area (Windows) or the menu bar (macOS), with MatDesktop's tray (TRAY-01 … TRAY-04): the menu in the order of
/// every Mat tray – "ThixBar 1.0.0", the state in words, "ThixBar öffnen", ThixBar's own items (the widgets with their values – a click opens
/// a widget's window –, "Widgets anzeigen", "Alle aktualisieren", "Pausieren"/"Fortsetzen", "Neues Widget …"), "Einstellungen …",
/// "Log-Ordner öffnen", "Update installieren …" while one waits, "Beenden". The state is the dot of the icon: running green, paused or a widget
/// in trouble amber.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const int WidgetsInMenu = 10;

    private readonly App _app;
    private readonly MatTrayMenu _menu;
    private readonly MatTray _tray;
    private bool _updateAvailable;
    private int _refreshPosted;

    public TrayIcon(App app)
    {
        _app = app;
        _menu = new MatTrayMenu(AppInfo.ProductName, AppInfo.Version, () => _ = _app.RequestExitAsync())
        {
            Open = () => _app.ShowMainWindow(),
            Settings = () => _app.ShowMainWindow(window => window.ShowSettings()),
            LogFolder = () => Ui.OpenExternal(AppPaths.LogDirectory),
        };
        Update();
        _tray = new MatTray(app, _menu, Mark());
        _tray.MenuOpening += (_, _) => Update();
        WidgetEngine.WidgetsChanged += OnChanged;
        WidgetEngine.PausedChanged += OnPaused;
        WidgetEngine.ReadingChanged += OnReading;
        SettingsService.Changed += OnSettings;
    }

    /// <summary>The model of the menu (MatTray builds the menu from it).</summary>
    public MatTrayMenu Menu => _menu;

    /// <summary>The state of the tray: paused or a widget failing waits (amber), else running.</summary>
    public static MatState State => WidgetEngine.IsPaused || !SettingsService.Get().ShowBar ? MatState.Waiting
        : WidgetEngine.Widgets.Any(widget => WidgetEngine.ReadingOf(widget.Id)?.Status is WidgetStatus.Error or WidgetStatus.Critical) ? MatState.Waiting
        : MatState.Running;

    /// <summary>The mark the tray icons are drawn from: the logo on Windows, the template image (black on transparent) on macOS.</summary>
    public static Bitmap Mark(bool? template = null) =>
        new(AssetLoader.Open(new Uri((template ?? OperatingSystem.IsMacOS()) ? "avares://ThixBar/Assets/tray-macos.png" : "avares://ThixBar/Assets/logo-64.png")));

    public void SetUpdateAvailable(bool available)
    {
        _updateAvailable = available;
        Refresh();
    }

    /// <summary>A notification of ThixBar's own (TRAY-04: a widget turned red, also with the window closed); a click opens the window.</summary>
    public void ShowNotification(string title, string text, bool isWarning = false, Action<MainWindow>? navigate = null) =>
        MatNotification.Show(title, text, isWarning, () => _app.ShowMainWindow(navigate));

    public void Dispose()
    {
        WidgetEngine.WidgetsChanged -= OnChanged;
        WidgetEngine.PausedChanged -= OnPaused;
        WidgetEngine.ReadingChanged -= OnReading;
        SettingsService.Changed -= OnSettings;
        _tray.Dispose();
    }

    private void OnChanged(object? sender, EventArgs e) => PostRefresh();

    private void OnPaused(object? sender, bool paused) => PostRefresh();

    private void OnSettings(object? sender, AppSettings settings) => PostRefresh();

    /// <summary>Only a change of a widget's status changes the icon (values change the menu when it opens).</summary>
    private void OnReading(object? sender, ReadingChange change)
    {
        if (change.Previous != change.Reading.Status)
        {
            PostRefresh();
        }
    }

    /// <summary>Something changed (any thread): the menu and the icon follow, once for many changes in a row.</summary>
    private void PostRefresh()
    {
        if (Interlocked.Exchange(ref _refreshPosted, 1) == 1)
        {
            return;
        }

        Ui.Post(() =>
        {
            Interlocked.Exchange(ref _refreshPosted, 0);
            Refresh();
        });
    }

    private void Refresh()
    {
        Update();
        _tray.Refresh();
    }

    /// <summary>The model: the state, ThixBar's own items and whether an update waits.</summary>
    private void Update()
    {
        _menu.State = State;
        var widgets = WidgetEngine.Widgets;
        var failing = widgets.Count(widget => WidgetEngine.ReadingOf(widget.Id)?.Status is WidgetStatus.Error);
        _menu.TooltipText = !SettingsService.Get().ShowBar ? T("Widgets ausgeblendet", "Widgets hidden")
            : WidgetEngine.IsPaused ? T("Pausiert – die Widgets werden nicht aktualisiert", "Paused – the widgets are not refreshed")
            : failing > 0 ? F("{0} · {1} ohne Antwort", "{0} · {1} without an answer", Texts.Count(widgets.Count, "Widget", "widget", "Widgets", "widgets"), failing)
            : widgets.Count == 0 ? T("Bereit – noch keine Widgets", "Ready – no widgets yet") : F("{0} aktiv", "{0} active", Texts.Count(widgets.Count, "Widget", "widget", "Widgets", "widgets"));
        _menu.InstallUpdate = _updateAvailable ? () => _app.ShowMainWindow(window => window.ShowSettings(Pages.SettingsPage.UpdatesTab)) : null;
        _menu.ClearOwn();
        foreach (var widget in widgets.Take(WidgetsInMenu))
        {
            var id = widget.Id;
            var value = WidgetEngine.ReadingOf(id)?.Text ?? "…";
            _menu.AddOwn($"{Short(widget.Name, 24)}: {Short(value, 28)}", () => _app.ShowWidget(id));
        }

        if (widgets.Count > 0)
        {
            _menu.AddOwnSeparator();
        }

        var settings = SettingsService.Get();
        _menu.AddOwn(settings.ShowBar ? T("Widgets ausblenden", "Hide widgets") : T("Widgets anzeigen", "Show widgets"), () => _app.SetBarShown(!SettingsService.Get().ShowBar),
            enabled: !AccessPolicy.IsConfigurationLocked);
        _menu.AddOwn(T("Alle aktualisieren", "Refresh all"), WidgetEngine.RefreshAll, enabled: widgets.Count > 0);
        _menu.AddOwn(WidgetEngine.IsPaused ? T("Fortsetzen", "Resume") : T("Pausieren", "Pause"), () => WidgetEngine.SetPaused(!WidgetEngine.IsPaused));
        _menu.AddOwn(T("Neues Widget …", "New widget …"), () => _app.ShowMainWindow(window => window.ShowTemplates()), enabled: !AccessPolicy.IsConfigurationLocked);
    }

    private static string Short(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";
}
