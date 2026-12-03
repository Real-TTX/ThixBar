using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// "So sieht es aus": the widgets on a Windows task bar and in a macOS menu bar, side by side with the clock of each – live from the engine (the
/// page "Darstellung") or for one widget as the form has it (the widget form). The task bar is drawn in the light or dark of the system's task
/// bar, the menu bar in the app's; both in the colours of MatDesktop's tokens.
/// </summary>
internal sealed class BarPreview : StackPanel
{
    private readonly BarStrip _windows = new() { IsLive = false };
    private readonly BarStrip _mac = new() { IsLive = false };
    private readonly Border _windowsBand = Band(10);
    private readonly Border _macBand = Band(8);
    private readonly TextBlock _windowsClock = Clock();
    private readonly TextBlock _macClock = Clock();
    private readonly bool _isLive;
    private int _rebuildPosted;

    public BarPreview(bool live)
    {
        _isLive = live;
        Spacing = 10;
        Children.Add(Row("monitor", "Windows-Taskleiste", _windowsBand, _windows, _windowsClock, rightAligned: true));
        Children.Add(Row("apps", "macOS-Menüleiste", _macBand, _mac, _macClock, rightAligned: true));
        ActualThemeVariantChanged += (_, _) => ApplyBands();
        ApplyBands();
    }

    public BarStrip WindowsStrip => _windows;

    public BarStrip MacStrip => _mac;

    /// <summary>Shows widgets with readings (the form: the widget as it is being made).</summary>
    public void Show(IReadOnlyList<Widget> widgets, Func<Guid, WidgetReading?> readingOf, Func<Guid, IReadOnlyList<HistoryPoint>> historyOf)
    {
        var settings = SettingsService.Get();
        _windows.Show(widgets, readingOf, historyOf, settings.Style, settings.FontSize, settings.Spacing);
        _mac.Show(widgets, readingOf, historyOf, WidgetStyle.Plain, settings.FontSize + 1, Math.Max(10, settings.Spacing + 6));
        var now = AppClock.Now;
        _windowsClock.Text = $"{now.ToString("HH:mm", WidgetFormat.German)}\n{now.ToString("dd.MM.yyyy", WidgetFormat.German)}";
        _macClock.Text = now.ToString("ddd d. MMM  HH:mm", WidgetFormat.German);
        ApplyBands();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_isLive)
        {
            return;
        }

        WidgetEngine.ReadingChanged += OnChanged;
        WidgetEngine.WidgetsChanged += OnChanged;
        SettingsService.Changed += OnChanged;
        ShowLive();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (!_isLive)
        {
            return;
        }

        WidgetEngine.ReadingChanged -= OnChanged;
        WidgetEngine.WidgetsChanged -= OnChanged;
        SettingsService.Changed -= OnChanged;
    }

    /// <summary>The widgets the engine shows now.</summary>
    public void ShowLive() => Show(WidgetEngine.Widgets, WidgetEngine.ReadingOf, WidgetEngine.HistoryOf);

    private void OnChanged(object? sender, object e)
    {
        if (Interlocked.Exchange(ref _rebuildPosted, 1) == 1)
        {
            return;
        }

        Ui.Post(() =>
        {
            Interlocked.Exchange(ref _rebuildPosted, 0);
            ShowLive();
        });
    }

    /// <summary>The task bar in the system's light or dark (Windows), the menu bar in the app's.</summary>
    private void ApplyBands()
    {
        var windowsDark = OperatingSystem.IsWindows() ? !Core.Platform.Windows.Taskbar.UsesLightTaskbar() : true;
        var macDark = WidgetPalette.IsDark(this);
        _windows.Dark = windowsDark;
        _mac.Dark = macDark;
        _windowsBand.Background = new SolidColorBrush(Shade(windowsDark));
        _windowsBand.BorderBrush = WidgetPalette.ChipBorder(windowsDark);
        _macBand.Background = WidgetPalette.Faint(Shade(macDark), 220);
        _macBand.BorderBrush = WidgetPalette.ChipBorder(macDark);
        _windowsClock.Foreground = WidgetPalette.Brush(WidgetColor.Default, windowsDark);
        _macClock.Foreground = WidgetPalette.Brush(WidgetColor.Default, macDark);
    }

    private static Color Shade(bool dark) => MatTheme.ToColor(MatTheme.ColorOf(dark ? "--mat-bg" : "--mat-surface", dark));

    private static Border Band(double radius) => new() { CornerRadius = new CornerRadius(radius), Padding = new Thickness(14, 5), MinHeight = 42, BorderThickness = new Thickness(1) };

    private static TextBlock Clock() => new() { FontSize = 11.5, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

    private static Grid Row(string icon, string label, Border band, BarStrip strip, TextBlock clock, bool rightAligned)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("190,*"), ColumnSpacing = 14 };
        var caption = new IconLabel { Icon = icon, Text = label, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(caption);
        // more widgets than the band is wide: the row gets smaller, never cut off
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
        var fit = new Viewbox
        {
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = rightAligned ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Child = strip,
        };
        content.Children.Add(fit);
        Grid.SetColumn(clock, 1);
        content.Children.Add(clock);
        band.Child = content;
        Grid.SetColumn(band, 1);
        grid.Children.Add(band);
        return grid;
    }
}
