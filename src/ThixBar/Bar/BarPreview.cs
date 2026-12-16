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
/// page "Darstellung") or for one widget as the form has it (the widget form). The task bar shows Start and a few programs in its middle and the
/// widgets on the side the setting says (right or left). The task bar is drawn in the light or dark of the system's task bar, the menu bar in the
/// app's; both in the colours of MatDesktop's tokens.
/// </summary>
internal sealed class BarPreview : StackPanel
{
    private readonly BarStrip _windows = new() { IsLive = false };
    private readonly BarStrip _mac = new() { IsLive = false };
    private readonly Border _windowsBand = Band(10);
    private readonly Border _macBand = Band(8);
    private readonly TextBlock _windowsClock = Clock();
    private readonly TextBlock _macClock = Clock();
    private readonly StackPanel _programs = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly Viewbox _windowsFit;
    private readonly Grid _windowsContent = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,*,Auto"), ColumnSpacing = 14 };
    private readonly bool _isLive;
    private int _rebuildPosted;

    public BarPreview(bool live)
    {
        _isLive = live;
        Spacing = 10;
        for (var index = 0; index < 5; index++)
        {
            _programs.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(index == 0 ? 4 : 5) });
        }

        _windowsFit = Fit(_windows, rightAligned: true);
        Children.Add(WindowsRow());
        Children.Add(Row("apps", T("macOS-Menüleiste", "macOS menu bar"), _macBand, Fit(_mac, rightAligned: true), _macClock));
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
        var culture = WidgetFormat.Culture;
        _windowsClock.Text = $"{now.ToString("t", culture)}\n{now.ToString("d", culture)}";
        // the menu bar of macOS: "Mo. 30. Nov.  14:32", "Mon Nov 30  2:32 PM"
        _macClock.Text = $"{now.ToString("ddd " + culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM"), culture)}  {now.ToString("t", culture)}";
        PlaceWindowsStrip(settings.Placement);
        ApplyBands();
    }

    /// <summary>Whether the preview shows the widgets on the left of the task bar (the setting "Taskleiste links").</summary>
    public bool ShowsLeft => Grid.GetColumn(_windowsFit) == 0;

    /// <summary>Left of the programs for "Taskleiste links", else before the clock.</summary>
    private void PlaceWindowsStrip(BarPlacement placement)
    {
        var left = placement == BarPlacement.TaskbarLeft;
        Grid.SetColumn(_windowsFit, left ? 0 : 2);
        // the widgets get all the room beside the programs, the other side only what it needs
        _windowsContent.ColumnDefinitions[0].Width = left ? GridLength.Star : GridLength.Auto;
        _windowsContent.ColumnDefinitions[2].Width = left ? GridLength.Auto : GridLength.Star;
        _windowsFit.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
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
        for (var index = 0; index < _programs.Children.Count; index++)
        {
            // Start in the accent, the programs as soft tiles
            ((Border)_programs.Children[index]).Background = index == 0
                ? WidgetPalette.Brush(WidgetColor.Accent, windowsDark)
                : WidgetPalette.Faint(WidgetPalette.ColorOf(WidgetColor.Muted, windowsDark), 110);
        }
        _macClock.Foreground = WidgetPalette.Brush(WidgetColor.Default, macDark);
    }

    private static Color Shade(bool dark) => MatTheme.ToColor(MatTheme.ColorOf(dark ? "--mat-bg" : "--mat-surface", dark));

    private static Border Band(double radius) => new() { CornerRadius = new CornerRadius(radius), Padding = new Thickness(14, 5), MinHeight = 42, BorderThickness = new Thickness(1) };

    private static TextBlock Clock() => new() { FontSize = 11.5, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The task bar: widgets on the left | Start and programs | widgets on the right | clock.</summary>
    private Grid WindowsRow()
    {
        var content = _windowsContent;
        content.Children.Add(_windowsFit);
        Grid.SetColumn(_programs, 1);
        content.Children.Add(_programs);
        Grid.SetColumn(_windowsClock, 3);
        content.Children.Add(_windowsClock);
        PlaceWindowsStrip(SettingsService.Get().Placement);
        return Row("monitor", T("Windows-Taskleiste", "Windows task bar"), _windowsBand, content);
    }

    /// <summary>More widgets than the band is wide: the row gets smaller, never cut off.</summary>
    private static Viewbox Fit(BarStrip strip, bool rightAligned) => new()
    {
        Stretch = Stretch.Uniform,
        StretchDirection = StretchDirection.DownOnly,
        HorizontalAlignment = rightAligned ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        Child = strip,
    };

    private static Grid Row(string icon, string label, Border band, Viewbox fit, TextBlock clock)
    {
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
        content.Children.Add(fit);
        Grid.SetColumn(clock, 1);
        content.Children.Add(clock);
        return Row(icon, label, band, content);
    }

    private static Grid Row(string icon, string label, Border band, Control content)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("190,*"), ColumnSpacing = 14 };
        grid.Children.Add(new IconLabel { Icon = icon, Text = label, VerticalAlignment = VerticalAlignment.Center });
        band.Child = content;
        Grid.SetColumn(band, 1);
        grid.Children.Add(band);
        return grid;
    }
}
