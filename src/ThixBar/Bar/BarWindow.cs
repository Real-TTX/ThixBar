using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;
using ThixBar.Core.Platform.Windows;

namespace ThixBar.Bar;

/// <summary>
/// The window that carries the widgets on Windows – in the task bar (on its right before the notification area, or on its left) or floating (above
/// the task bar bottom right, or at the top of the screen; also the bar of macOS when the menu bar is not used). In the task bar it has no background
/// of its own: the chips sit on the task bar, in its light or dark – and never on Start, the search or the buttons of the programs: it takes the
/// free place nearest to where the person wants it (<see cref="TaskbarSpace"/>, <see cref="TaskbarItems"/>), and when the widgets do not fit there
/// the first ones show with "+n" for the rest. Dragging it with the mouse moves it (left or right, how far from the end). It is a tool window that
/// never takes the focus, is put above the task bar again whenever another window comes to the front, follows the task bar when it moves or
/// changes its size, and steps aside while a program runs in full screen; with a task bar that hides itself only the floating places show it (the
/// task bar would cover it half the time).
/// </summary>
internal sealed class BarWindow : Window
{
    private readonly BarStrip _strip = new();
    private readonly Border _frame = new() { VerticalAlignment = VerticalAlignment.Stretch };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private IDisposable? _foregroundWatch;
    private bool _wanted;
    private PixelPoint? _pressedAt;
    private PixelPoint _pressedPosition;
    private bool _dragging;
    private Placed _placed;
    private TaskbarInfo? _placedOn;

    /// <summary>Where <see cref="Place"/> put the bar last – what dragging moves (a setting for the task bar on a vertical one floats at the top).</summary>
    private enum Placed
    {
        Hidden,
        Taskbar,
        BottomRight,
        Top,
    }

    public BarWindow()
    {
        Title = "ThixBar – Widgets";
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        CanResize = false;
        Background = null; // transparent: the window has no colour of its own
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        SizeToContent = SizeToContent.Width;
        _frame.Child = _strip;
        Content = _frame;
        _strip.ChipClicked += (_, chip) => ChipClicked?.Invoke(this, chip);
        _strip.ChipMenuRequested += (_, chip) => ChipMenuRequested?.Invoke(this, chip);
        _strip.MoreClicked += (_, more) => MoreClicked?.Invoke(this, more);
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Direct);
        _timer.Tick += (_, _) => Place();
        Opened += (_, _) =>
        {
            if (OperatingSystem.IsWindows() && TryGetPlatformHandle()?.Handle is { } handle && handle != IntPtr.Zero)
            {
                Taskbar.MakeToolWindow(handle);
                Taskbar.KeepOnTop(handle);
                _foregroundWatch ??= Taskbar.WatchForeground(() =>
                {
                    TaskbarItems.Refresh();
                    Dispatcher.UIThread.Post(KeepOnTop);
                });
            }

            Place();
        };
        SizeChanged += (_, _) => Place();
        WidgetEngine.WidgetsChanged += OnWidgetsChanged;
        SettingsService.Changed += OnSettingsChanged;
        if (OperatingSystem.IsWindows())
        {
            TaskbarItems.Changed += OnTaskbarChanged;
        }
    }

    public event EventHandler<WidgetChip>? ChipClicked;

    public event EventHandler<WidgetChip>? ChipMenuRequested;

    /// <summary>Raised when the chip "+n" is clicked (the widgets the task bar has no room for).</summary>
    public event EventHandler<Control>? MoreClicked;

    public BarStrip Strip => _strip;

    /// <summary>The bar should be on the screen (the setting "Widgets anzeigen" and at least one widget); it may still step aside.</summary>
    public void SetWanted(bool wanted)
    {
        _wanted = wanted;
        if (wanted)
        {
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }

        Place();
    }

    /// <summary>Ends the bar for good (the application ends).</summary>
    public void Shutdown()
    {
        _timer.Stop();
        _foregroundWatch?.Dispose();
        if (OperatingSystem.IsWindows())
        {
            TaskbarItems.Changed -= OnTaskbarChanged;
            TaskbarItems.Watch(false);
        }

        WidgetEngine.WidgetsChanged -= OnWidgetsChanged;
        SettingsService.Changed -= OnSettingsChanged;
        Close();
    }

    private void OnWidgetsChanged(object? sender, EventArgs e) => Ui.Post(Place);

    private void OnSettingsChanged(object? sender, AppSettings settings) => Ui.Post(Place);

    private void OnTaskbarChanged(object? sender, EventArgs e) => Ui.Post(Place);

    private void KeepOnTop()
    {
        if (IsVisible && OperatingSystem.IsWindows() && TryGetPlatformHandle()?.Handle is { } handle && handle != IntPtr.Zero)
        {
            Taskbar.KeepOnTop(handle);
        }
    }

    /// <summary>Where the bar goes now – or whether it hides – by the setting, the task bar, what sits in it and the screen.</summary>
    private void Place()
    {
        if (_dragging)
        {
            return;
        }

        var settings = SettingsService.Get();
        var placement = OperatingSystem.IsWindows() ? settings.Placement : BarPlacement.FloatingTop;
        var taskbar = OperatingSystem.IsWindows() ? Taskbar.Find() : null;
        var inTaskbar = placement is BarPlacement.TaskbarLeft or BarPlacement.TaskbarRight && taskbar is { IsHorizontal: true };
        var hide = !_wanted || WidgetEngine.Widgets.Count == 0
                   || settings.HideInFullScreen && OperatingSystem.IsWindows() && Taskbar.IsFullScreenAppRunning()
                   || inTaskbar && taskbar is { IsAutoHide: true };
        if (OperatingSystem.IsWindows())
        {
            TaskbarItems.Watch(!hide && inTaskbar);
        }

        var scaling = RenderScaling > 0 ? RenderScaling : 1;
        BarSpot? spot = null;
        if (!hide && inTaskbar && OperatingSystem.IsWindows() && !TaskbarItems.IsKnown)
        {
            // the first look at the task bar is a moment away: until then the bar does not know where the buttons are
            hide = true;
        }
        else if (!hide && inTaskbar && taskbar is { } found)
        {
            // the free place of the task bar nearest to where the person wants the widgets (none at all: the bar waits for room)
            var wanted = (int)Math.Ceiling(_strip.NaturalWidth * scaling);
            var minimum = (int)Math.Ceiling(_strip.MoreWidth * scaling);
            var useful = (int)Math.Ceiling(_strip.FirstWidth * scaling);
            var items = OperatingSystem.IsWindows() ? TaskbarItems.Items : null;
            spot = TaskbarSpace.Place(found, items, placement == BarPlacement.TaskbarLeft, wanted, settings.PlacementOffset, minimum, scaling, useful);
            hide = spot is null;
        }

        if (hide)
        {
            _placed = Placed.Hidden;
            if (IsVisible)
            {
                Hide();
            }

            return;
        }

        var dark = inTaskbar ? OperatingSystem.IsWindows() && !Taskbar.UsesLightTaskbar() : WidgetPalette.IsDark(this);
        _strip.Dark = dark;
        StyleFrame(inTaskbar, dark);
        if (!IsVisible)
        {
            Show();
        }

        if (inTaskbar && taskbar is { } bar && spot is { } room)
        {
            Height = bar.Height / scaling;
            _strip.Fit(room.Width / scaling);
            var widthPixels = (int)Math.Ceiling(Bounds.Width * scaling);
            Position = new PixelPoint(room.XFor(widthPixels), bar.Top);
            (_placed, _placedOn) = (Placed.Taskbar, bar);
        }
        else if (Screens.Primary is { } screen)
        {
            Height = Math.Round(settings.FontSize * 2.3) + 16;
            var area = screen.WorkingArea;
            var margin = (int)(10 * scaling);
            var frame = _frame.Padding.Left + _frame.Padding.Right + _frame.BorderThickness.Left + _frame.BorderThickness.Right;
            var space = placement == BarPlacement.FloatingBottomRight ? area.Width - 2 * margin - settings.PlacementOffset : area.Width - 2 * margin;
            _strip.Fit(Math.Max(_strip.MoreWidth, space / scaling - frame));
            var widthPixels = (int)Math.Ceiling(Bounds.Width * scaling);
            var heightPixels = (int)Math.Ceiling(Height * scaling);
            Position = placement == BarPlacement.FloatingBottomRight
                ? new PixelPoint(Math.Max(area.X + margin, area.Right - widthPixels - margin - settings.PlacementOffset), area.Bottom - heightPixels - margin)
                : new PixelPoint(area.X + (area.Width - widthPixels) / 2, area.Y + margin);
            _placed = placement == BarPlacement.FloatingBottomRight ? Placed.BottomRight : Placed.Top;
        }

        KeepOnTop();
    }

    // ---- Dragging the bar: in the task bar left or right and how far from the end, floating bottom right how far from the right ----------------

    private bool CanDrag => OperatingSystem.IsWindows() && _placed is Placed.Taskbar or Placed.BottomRight && !AccessPolicy.IsConfigurationLocked;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && CanDrag)
        {
            _pressedAt = this.PointToScreen(e.GetPosition(this));
            _pressedPosition = Position;
        }
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressedAt is not { } pressedAt || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var scaling = RenderScaling > 0 ? RenderScaling : 1;
        var moved = this.PointToScreen(e.GetPosition(this)).X - pressedAt.X;
        if (!_dragging)
        {
            if (Math.Abs(moved) < 10 * scaling)
            {
                return;
            }

            // a drag, not a click: the bar follows the mouse
            _dragging = true;
            e.Pointer.Capture(this);
            Cursor = new Cursor(StandardCursorType.SizeWestEast);
        }

        e.Handled = true;
        var (left, right) = DragRange(scaling);
        var width = (int)Math.Ceiling(Bounds.Width * scaling);
        Position = new PixelPoint(Math.Clamp(_pressedPosition.X + moved, left, Math.Max(left, right - width)), Position.Y);
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            _pressedAt = null;
            return;
        }

        // the bar was dragged: no click on the widget under the mouse
        e.Handled = true;
        e.Pointer.Capture(null);
        Drop();
    }

    /// <summary>Where the bar may be dragged (pixels): the place for widgets in the task bar, the screen within its margins when floating.</summary>
    private (int Left, int Right) DragRange(double scaling)
    {
        if (_placed == Placed.Taskbar && _placedOn is { } bar)
        {
            return TaskbarSpace.Ends(bar, scaling);
        }

        var margin = (int)(10 * scaling);
        return Screens.Primary is { } screen
            ? (screen.WorkingArea.X + margin, screen.WorkingArea.Right - margin)
            : (Position.X, Position.X + (int)(Bounds.Width * scaling));
    }

    /// <summary>The bar was let go: its side and distance become the setting (where it would cover a button, it moves to the nearest free place).</summary>
    private void Drop()
    {
        EndDrag();
        var scaling = RenderScaling > 0 ? RenderScaling : 1;
        var width = (int)Math.Ceiling(Bounds.Width * scaling);
        try
        {
            if (_placed == Placed.Taskbar && _placedOn is { } bar)
            {
                var (left, offset) = TaskbarSpace.SideOf(bar, Position.X, width, scaling);
                SettingsService.Update(current => current with
                {
                    Placement = left ? BarPlacement.TaskbarLeft : BarPlacement.TaskbarRight,
                    PlacementOffset = Math.Min(offset, SettingsService.MaxPlacementOffset),
                });
            }
            else if (_placed == Placed.BottomRight && Screens.Primary is { } screen)
            {
                var offset = screen.WorkingArea.Right - (int)(10 * scaling) - (Position.X + width);
                SettingsService.Update(current => current with { PlacementOffset = Math.Clamp(offset, 0, SettingsService.MaxPlacementOffset) });
            }
        }
        catch (BusinessException exception)
        {
            Log.Warning($"The bar could not be moved: {exception.Message}");
        }

        Place();
    }

    private void EndDrag()
    {
        _dragging = false;
        _pressedAt = null;
        Cursor = null;
    }

    /// <summary>In the task bar no frame (the task bar is the background); floating a rounded glass panel in the theme.</summary>
    private void StyleFrame(bool inTaskbar, bool dark)
    {
        if (inTaskbar)
        {
            _frame.Background = null;
            _frame.BorderThickness = new Thickness(0);
            _frame.Padding = new Thickness(0, 4);
            return;
        }

        _frame.Background = WidgetPalette.Faint(MatDesktop.MatTheme.ToColor(MatDesktop.MatTheme.ColorOf("--mat-surface", dark)), 236);
        _frame.BorderBrush = WidgetPalette.ChipBorder(dark);
        _frame.BorderThickness = new Thickness(1);
        _frame.CornerRadius = new CornerRadius(12);
        _frame.Padding = new Thickness(8, 6);
    }
}
