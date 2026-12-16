using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixBar.Browser;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// A dashboard of Home Assistant in a window of its own, opened next to its widget (the click of a widget or a quick action): the page of Home
/// Assistant in the browser of the system (WebView2 / WKWebView), signed in with the token of the data source on this computer (the token goes
/// only to the page of the data source), the sidebar closed. Above it the name, Neu laden, Im Browser öffnen and Schließen. Without a browser
/// engine (or when it fails) it says so and offers the browser. Closed by Esc or a click elsewhere, like the other windows of the bar.
/// </summary>
internal sealed class DashboardWindow : Window
{
    private readonly Border _host = new();
    private readonly InfoBar _message = new();
    private readonly Uri _address;
    private readonly BarAnchor? _anchor;
    private IBrowser? _browser;
    private bool _closing;

    public DashboardWindow(Widget widget, WidgetAction action, BarAnchor? anchor)
    {
        WidgetId = widget.Id;
        _anchor = anchor;
        var connectionId = WidgetService.HomeAssistantOf(widget, action);
        var (address, script) = HomeAssistantEntities.Dashboard(connectionId, action.Target);
        _address = address;
        Title = $"{widget.Name} – Home Assistant";
        Icon = MatWindow.DefaultIcon;
        SystemDecorations = SystemDecorations.BorderOnly;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = true;
        Width = action.Width;
        Height = action.Height + 52;
        this.Use(BackgroundProperty, "Mat.Surface");

        var name = new TextBlock { Text = widget.Name, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var icon = new MatIcon { Icon = "home", Size = 18, VerticalAlignment = VerticalAlignment.Center };
        icon.Use(MatIcon.ForegroundProperty, "Mat.AccentText");
        var reload = IconButton("refresh", T("Neu laden", "Reload"));
        reload.Click += (_, _) => _browser?.Reload();
        var external = IconButton("external", T("Im Browser öffnen", "Open in browser"));
        external.Click += (_, _) => OpenInBrowser();
        var close = IconButton("x", T("Schließen", "Close"));
        close.Click += (_, _) => CloseOnce();
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), ColumnSpacing = 6, Margin = new Thickness(12, 8) };
        head.Children.Add(icon);
        Grid.SetColumn(name, 1);
        head.Children.Add(name);
        Grid.SetColumn(reload, 2);
        head.Children.Add(reload);
        Grid.SetColumn(external, 3);
        head.Children.Add(external);
        Grid.SetColumn(close, 4);
        head.Children.Add(close);
        head.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        };

        var root = new DockPanel();
        root.Children.Add(Docked(head, Dock.Top));
        root.Children.Add(Docked(new Border { Height = 1 }.Use(Border.BackgroundProperty, "Mat.Border"), Dock.Top));
        root.Children.Add(Docked(_message, Dock.Top));
        root.Children.Add(_host);
        Content = root;
        _message.Margin = new Thickness(12, 8);
        AutomationProperties.SetName(this, Title);

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseOnce();
            }
        };
        // a click into the page (the browser's own window inside this one) is no click elsewhere
        Deactivated += (_, _) => Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            if (!IsStillInFront())
            {
                CloseOnce();
            }
        }, TimeSpan.FromMilliseconds(150));
        Opened += async (_, _) =>
        {
            Place();
            Activate();
            var connection = ConnectionService.Get(connectionId);
            var certificateOrigin = connection is { AllowInvalidCertificate: true } && Uri.TryCreate(connection.Url, UriKind.Absolute, out var source)
                ? source.GetLeftPart(UriPartial.Authority)
                : "";
            await StartAsync(script, certificateOrigin);
        };
        Closed += (_, _) => _browser?.Close();
    }

    /// <summary>The widget whose click opened it (a second click on it closes it).</summary>
    public Guid WidgetId { get; }

    /// <summary>The address of the dashboard (tests).</summary>
    public Uri Address => _address;

    public InfoBar Message => _message;

    public void CloseOnce()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        Close();
    }

    private async Task StartAsync(string script, string certificateOrigin)
    {
        var browser = Browsers.Factory();
        if (browser is null)
        {
            _message.Show(T("Auf diesem System gibt es keinen eingebauten Browser – „Im Browser öffnen“ zeigt das Dashboard.",
                "This system has no built-in browser – “Open in browser” shows the dashboard."), InfoSeverity.Warning);
            return;
        }

        _browser = browser;
        _host.Child = browser.Control;
        try
        {
            await browser.StartAsync(new BrowserOptions(_address, Path.Combine(AppPaths.DataDirectory, "webview"), script, certificateOrigin));
            if (script.Length == 0)
            {
                _message.Show(T("Auf diesem Computer ist für die Datenquelle kein Token gespeichert – Home Assistant fragt nach der Anmeldung.",
                    "No token is saved for the data source on this computer – Home Assistant asks you to sign in."), InfoSeverity.Info);
            }
            else if (OperatingSystem.IsMacOS() && certificateOrigin.Length > 0)
            {
                _message.Show(T("Ein selbstsigniertes Zertifikat lässt der Browser des Mac hier nicht zu – bleibt die Seite leer, zeigt „Im Browser öffnen“ das Dashboard.",
                    "The Mac’s browser does not allow a self-signed certificate here – if the page stays empty, “Open in browser” shows the dashboard."), InfoSeverity.Info);
            }
        }
        catch (BusinessException exception)
        {
            _host.Child = null;
            _browser = null;
            _message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    /// <summary>Whether this window (or the browser inside it) is still in front – Windows only; elsewhere the page is part of the window.</summary>
    private bool IsStillInFront()
    {
        if (IsActive)
        {
            return true;
        }

        if (!OperatingSystem.IsWindows() || TryGetPlatformHandle()?.Handle is not { } own || own == IntPtr.Zero)
        {
            return false;
        }

        var front = GetForegroundWindow();
        return front == own || IsChild(own, front);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsChild(IntPtr parent, IntPtr window);

    private void OpenInBrowser()
    {
        try
        {
            Core.Platform.FileSystemActions.Open(_address.AbsoluteUri);
            CloseOnce();
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _message.Show(F("Der Browser ließ sich nicht öffnen ({0}).", "The browser could not be opened ({0}).", exception.Message), InfoSeverity.Error);
        }
    }

    /// <summary>Next to its widget – above a bar at the bottom, below a bar at the top –, kept on the screen; without a widget bottom right.</summary>
    private void Place()
    {
        var screen = _anchor is { } anchor ? Screens.ScreenFromPoint(anchor.Widget.Center) ?? Screens.Primary : Screens.Primary;
        if (screen is null)
        {
            return;
        }

        var scaling = RenderScaling > 0 ? RenderScaling : 1;
        var width = (int)Math.Ceiling(Width * scaling);
        var height = (int)Math.Ceiling(Height * scaling);
        var area = screen.WorkingArea;
        var gap = (int)(8 * scaling);
        var (x, y) = _anchor is { } at
            ? (at.Widget.Center.X - width / 2, at.BarAtTop ? at.Widget.Bottom + gap : at.Widget.Y - height - gap)
            : (area.Right - width - gap * 2, area.Bottom - height - gap * 2);
        Position = new PixelPoint(Math.Clamp(x, area.X, Math.Max(area.X, area.Right - width)), Math.Clamp(y, area.Y, Math.Max(area.Y, area.Bottom - height)));
    }

    private static Button IconButton(string icon, string name)
    {
        var button = new Button { Content = new MatIcon { Icon = icon, Size = 16 }, Padding = new Thickness(7), MinWidth = 0 };
        ToolTip.SetTip(button, name);
        return PageLayout.Named(button, name);
    }

    private static Control Docked(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }
}
