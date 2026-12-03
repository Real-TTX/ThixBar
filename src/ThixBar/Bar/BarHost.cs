using Avalonia;
using Avalonia.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// Puts the widgets where they belong on this system and answers their clicks:
///   Windows: the bar window in the task bar or floating (<see cref="BarWindow"/>).
///   macOS:   one entry per widget in the menu bar (<see cref="MenuBarHost"/>) – or the floating bar when the menu bar is switched off.
/// A click does what the widget says (its window, a web address, a script, a service of Home Assistant …); a right click opens its menu. Only one
/// popup of the bar is open at a time.
/// </summary>
internal sealed class BarHost : IDisposable
{
    private BarWindow? _window;
    private MenuBarHost? _menuBar;
    private BarPopup? _popup;
    private DashboardWindow? _dashboard;

    public BarHost()
    {
        SettingsService.Changed += OnSettings;
    }

    /// <summary>The bar window (null on a Mac that uses the menu bar).</summary>
    public BarWindow? Window => _window;

    /// <summary>The popup open now (the window or the menu of a widget).</summary>
    public BarPopup? Popup => _popup;

    public void Start() => Apply();

    public void Dispose()
    {
        SettingsService.Changed -= OnSettings;
        _popup?.CloseOnce();
        _window?.Shutdown();
        _window = null;
        if (OperatingSystem.IsMacOS())
        {
            _menuBar?.Dispose();
        }

        _menuBar = null;
    }

    /// <summary>Opens the window of a widget: under its chip or entry when it is in the bar, else bottom right (above the tray).</summary>
    public void ShowWidget(Guid id, BarAnchor? anchor = null)
    {
        _popup?.CloseOnce();
        var window = new WidgetWindow(id);
        _popup = window;
        window.Closed += (_, _) =>
        {
            if (_popup == window)
            {
                _popup = null;
            }
        };
        window.ShowAt(anchor ?? AnchorOf(id) ?? FallbackAnchor());
    }

    /// <summary>A dashboard of Home Assistant in its window (a click or a quick action of a widget); a second click on the widget closes it.</summary>
    public void ShowDashboard(Widget widget, WidgetAction action, BarAnchor? anchor = null)
    {
        _popup?.CloseOnce();
        _dashboard?.CloseOnce();
        try
        {
            var window = new DashboardWindow(widget, action, anchor ?? AnchorOf(widget.Id));
            _dashboard = window;
            window.Closed += (_, _) =>
            {
                if (_dashboard == window)
                {
                    _dashboard = null;
                }
            };
            window.Show();
        }
        catch (BusinessException exception)
        {
            App.Instance.Notify(widget.Name, exception.Message, isWarning: true);
        }
    }

    /// <summary>The widgets the task bar has no room for, above their chip "+n"; a second click on it closes them.</summary>
    public void ShowMore(Control more)
    {
        if (_popup is MoreWindow open)
        {
            open.CloseOnce();
            return;
        }

        var hidden = _window?.Strip.Overflow.Select(widget => widget.Id).ToList() ?? [];
        if (hidden.Count == 0)
        {
            return;
        }

        _popup?.CloseOnce();
        var anchor = AnchorOf(more);
        var window = new MoreWindow(hidden);
        _popup = window;
        window.ChipClicked += (_, chip) =>
        {
            if (chip.Widget is { } widget)
            {
                window.CloseOnce();
                _ = ClickAsync(widget.Id, anchor);
            }
        };
        window.ChipMenuRequested += (_, chip) =>
        {
            if (chip.Widget is { } widget)
            {
                ShowMenu(widget.Id, anchor);
            }
        };
        window.Closed += (_, _) =>
        {
            if (_popup == window)
            {
                _popup = null;
            }
        };
        window.ShowAt(anchor);
    }

    /// <summary>The menu of a widget (right click).</summary>
    public void ShowMenu(Guid id, BarAnchor anchor)
    {
        _popup?.CloseOnce();
        var menu = new WidgetMenuWindow(id, () => Ui.Post(() => ShowWidget(id, anchor)));
        _popup = menu;
        menu.Closed += (_, _) =>
        {
            if (_popup == menu)
            {
                _popup = null;
            }
        };
        menu.ShowAt(anchor);
    }

    /// <summary>A click on a widget: what its click action says.</summary>
    public async Task ClickAsync(Guid id, BarAnchor anchor)
    {
        if (WidgetService.Get(id) is not { } widget)
        {
            return;
        }

        switch (widget.Click.Kind)
        {
            case ActionKind.None:
                return;
            case ActionKind.ShowDetails:
                if (_popup is WidgetWindow open && open.WidgetId == id)
                {
                    open.CloseOnce();
                    return;
                }

                ShowWidget(id, anchor);
                return;
            case ActionKind.HomeAssistantDashboard:
                if (_dashboard is { } shown && shown.WidgetId == id)
                {
                    shown.CloseOnce();
                    return;
                }

                ShowDashboard(widget, widget.Click, anchor);
                return;
            default:
                try
                {
                    await ActionService.RunAsync(widget, widget.Click);
                }
                catch (BusinessException exception)
                {
                    App.Instance.Notify(widget.Name, exception.Message, isWarning: true);
                }

                return;
        }
    }

    private void OnSettings(object? sender, AppSettings settings) => Ui.Post(Apply);

    private void Apply()
    {
        var settings = SettingsService.Get();
        var useMenuBar = OperatingSystem.IsMacOS() && settings.UseMenuBar;
        if (useMenuBar && OperatingSystem.IsMacOS())
        {
            _window?.SetWanted(false);
            _menuBar ??= new MenuBarHost((id, isRight, anchor) =>
            {
                if (isRight)
                {
                    ShowMenu(id, anchor);
                }
                else
                {
                    _ = ClickAsync(id, anchor);
                }
            });
            _menuBar.SetWanted(settings.ShowBar);
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            _menuBar?.SetWanted(false);
        }

        if (_window is null)
        {
            _window = new BarWindow();
            _window.ChipClicked += (_, chip) =>
            {
                if (chip.Widget is { } widget)
                {
                    _ = ClickAsync(widget.Id, AnchorOf(chip));
                }
            };
            _window.ChipMenuRequested += (_, chip) =>
            {
                if (chip.Widget is { } widget)
                {
                    ShowMenu(widget.Id, AnchorOf(chip));
                }
            };
            _window.MoreClicked += (_, more) => ShowMore(more);
        }

        _window.SetWanted(settings.ShowBar);
    }

    /// <summary>The place of a chip on the screen (pixels) and where the bar is.</summary>
    private BarAnchor AnchorOf(Control chip)
    {
        var topLeft = chip.PointToScreen(new Point(0, 0));
        var bottomRight = chip.PointToScreen(new Point(chip.Bounds.Width, chip.Bounds.Height));
        var atTop = !OperatingSystem.IsWindows() || SettingsService.Get().Placement == BarPlacement.FloatingTop;
        return new BarAnchor(new PixelRect(topLeft, bottomRight), atTop);
    }

    private BarAnchor? AnchorOf(Guid id) =>
        _window is { IsVisible: true } && _window.Strip.Chips.FirstOrDefault(chip => chip.Widget?.Id == id) is { } chip
            ? AnchorOf(chip.IsVisible ? chip : _window.Strip.More)
            : null;

    /// <summary>No chip to open at (menu bar, tray, a hidden bar): bottom right on Windows, top right on macOS.</summary>
    private static BarAnchor FallbackAnchor()
    {
        var screen = App.Instance.MainWindow?.Screens.Primary;
        if (screen is null)
        {
            return new BarAnchor(new PixelRect(1600, 1000, 1, 1), BarAtTop: false);
        }

        var area = screen.WorkingArea;
        var margin = (int)(220 * screen.Scaling);
        return OperatingSystem.IsMacOS()
            ? new BarAnchor(new PixelRect(area.Right - margin, area.Y - 1, 1, 1), BarAtTop: true)
            : new BarAnchor(new PixelRect(area.Right - margin, area.Bottom, 1, 1), BarAtTop: false);
    }
}
