using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;
using ThixBar.Core.Platform.Windows;

namespace ThixBar.Bar;

/// <summary>
/// The window that carries the widgets on Windows – in the task bar (left of the notification area or at its left end) or floating (above the task
/// bar bottom right, or at the top of the screen; also the bar of macOS when the menu bar is not used). In the task bar it has no background of
/// its own: the chips sit on the task bar, in its light or dark. It is a tool window that never takes the focus, is put above the task bar again
/// whenever another window comes to the front, follows the task bar when it moves or changes its size, and steps aside while a program runs in
/// full screen; with a task bar that hides itself only the floating places show it (the task bar would cover it half the time).
/// </summary>
internal sealed class BarWindow : Window
{
    private readonly BarStrip _strip = new();
    private readonly Border _frame = new() { VerticalAlignment = VerticalAlignment.Stretch };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private IDisposable? _foregroundWatch;
    private bool _wanted;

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
        _timer.Tick += (_, _) => Place();
        Opened += (_, _) =>
        {
            if (OperatingSystem.IsWindows() && TryGetPlatformHandle()?.Handle is { } handle && handle != IntPtr.Zero)
            {
                Taskbar.MakeToolWindow(handle);
                Taskbar.KeepOnTop(handle);
                _foregroundWatch ??= Taskbar.WatchForeground(() => Dispatcher.UIThread.Post(KeepOnTop));
            }

            Place();
        };
        SizeChanged += (_, _) => Place();
        WidgetEngine.WidgetsChanged += OnWidgetsChanged;
        SettingsService.Changed += OnSettingsChanged;
    }

    public event EventHandler<WidgetChip>? ChipClicked;

    public event EventHandler<WidgetChip>? ChipMenuRequested;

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
        WidgetEngine.WidgetsChanged -= OnWidgetsChanged;
        SettingsService.Changed -= OnSettingsChanged;
        Close();
    }

    private void OnWidgetsChanged(object? sender, EventArgs e) => Ui.Post(Place);

    private void OnSettingsChanged(object? sender, AppSettings settings) => Ui.Post(Place);

    private void KeepOnTop()
    {
        if (IsVisible && OperatingSystem.IsWindows() && TryGetPlatformHandle()?.Handle is { } handle && handle != IntPtr.Zero)
        {
            Taskbar.KeepOnTop(handle);
        }
    }

    /// <summary>Where the bar goes now – or whether it hides – by the setting, the task bar and the screen.</summary>
    private void Place()
    {
        var settings = SettingsService.Get();
        var placement = OperatingSystem.IsWindows() ? settings.Placement : BarPlacement.FloatingTop;
        var taskbar = OperatingSystem.IsWindows() ? Taskbar.Find() : null;
        var inTaskbar = placement is BarPlacement.TaskbarLeft or BarPlacement.TaskbarRight && taskbar is { IsHorizontal: true };
        var hide = !_wanted || WidgetEngine.Widgets.Count == 0
                   || settings.HideInFullScreen && OperatingSystem.IsWindows() && Taskbar.IsFullScreenAppRunning()
                   || inTaskbar && taskbar is { IsAutoHide: true };
        if (hide)
        {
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

        var scaling = RenderScaling > 0 ? RenderScaling : 1;
        var widthPixels = (int)Math.Ceiling(Bounds.Width * scaling);
        if (inTaskbar && taskbar is { } bar)
        {
            Height = bar.Height / scaling;
            var x = placement == BarPlacement.TaskbarLeft
                ? bar.Left + (int)(12 * scaling) + settings.PlacementOffset
                : (bar.NotifyLeft ?? bar.Right - (int)(260 * scaling)) - widthPixels - (int)(8 * scaling) - settings.PlacementOffset;
            Position = new PixelPoint(Math.Max(bar.Left, x), bar.Top);
        }
        else if (Screens.Primary is { } screen)
        {
            Height = Math.Round(settings.FontSize * 2.3) + 16;
            var area = screen.WorkingArea;
            var heightPixels = (int)Math.Ceiling(Height * scaling);
            var margin = (int)(10 * scaling);
            Position = placement == BarPlacement.FloatingBottomRight
                ? new PixelPoint(area.Right - widthPixels - margin - settings.PlacementOffset, area.Bottom - heightPixels - margin)
                : new PixelPoint(area.X + (area.Width - widthPixels) / 2, area.Y + margin);
        }

        KeepOnTop();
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
