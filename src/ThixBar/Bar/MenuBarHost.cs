using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using MatDesktop;
using ThixBar.Core.Business;
using ThixBar.Core.Models;
using ThixBar.Core.Platform.Mac;

namespace ThixBar.Bar;

/// <summary>
/// The widgets in the menu bar of macOS: one entry each (MacStatusItems). A widget of text: its icon as a template image (the menu bar colours
/// it like its own), its text in the menu bar's font and the colours of the widget (the plain text in the menu bar's own colour). A widget with
/// a curve, bars, rings, a switch or values on top of each other: the widget itself as a picture (<see cref="WidgetChip"/>, the ONE code base of
/// the bar, drawn at twice the size in the light or dark of the menu bar). Follows the engine; a click opens the widget's window under the entry,
/// a right click its menu.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class MenuBarHost : IDisposable
{
    private readonly Action<Guid, bool, BarAnchor> _clicked;
    private readonly Dictionary<string, byte[]> _icons = [];

    /// <summary>Light or dark as each entry was drawn last (a change of the menu bar draws it again).</summary>
    private readonly Dictionary<Guid, bool> _drawnDark = [];
    private readonly Avalonia.Threading.DispatcherTimer _appearance = new() { Interval = TimeSpan.FromSeconds(30) };
    private IReadOnlyList<Guid> _order = [];
    private bool _wanted;
    private int _rebuildPosted;

    public MenuBarHost(Action<Guid, bool, BarAnchor> clicked)
    {
        _clicked = clicked;
        MacStatusItems.Clicked += OnClicked;
        WidgetEngine.ReadingChanged += OnReading;
        WidgetEngine.WidgetsChanged += OnWidgets;
        SettingsService.Changed += OnSettings;
        // the system's light / dark at once; the menu bar's own (it follows the wallpaper) every half minute
        if (Application.Current?.PlatformSettings is { } platform)
        {
            platform.ColorValuesChanged += OnColors;
        }

        _appearance.Tick += (_, _) => RedrawChangedAppearance();
        _appearance.Start();
    }

    private void OnColors(object? sender, Avalonia.Platform.PlatformColorValues values) => Ui.Post(RedrawChangedAppearance);

    /// <summary>Draws again the entries whose light / dark the menu bar changed since they were drawn.</summary>
    private void RedrawChangedAppearance()
    {
        if (!_wanted)
        {
            return;
        }

        foreach (var widget in WidgetEngine.Widgets.Where(widget => _drawnDark.ContainsKey(widget.Id)))
        {
            bool? dark;
            try
            {
                dark = MacStatusItems.IsDark(widget.Id);
            }
            catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException or System.Runtime.InteropServices.MarshalDirectiveException)
            {
                return;
            }

            if (dark is { } now && now != _drawnDark[widget.Id])
            {
                Set(widget, WidgetEngine.ReadingOf(widget.Id));
            }
        }
    }

    public void SetWanted(bool wanted)
    {
        _wanted = wanted;
        Rebuild();
    }

    public void Dispose()
    {
        MacStatusItems.Clicked -= OnClicked;
        WidgetEngine.ReadingChanged -= OnReading;
        WidgetEngine.WidgetsChanged -= OnWidgets;
        SettingsService.Changed -= OnSettings;
        if (Application.Current?.PlatformSettings is { } platform)
        {
            platform.ColorValuesChanged -= OnColors;
        }

        _appearance.Stop();
        _drawnDark.Clear();
        MacStatusItems.RemoveAll();
    }

    private void OnReading(object? sender, ReadingChange change) => Ui.Post(() =>
    {
        if (_wanted && _order.Contains(change.Widget.Id))
        {
            Set(change.Widget, change.Reading);
        }
    });

    private void OnWidgets(object? sender, EventArgs e) => PostRebuild();

    private void OnSettings(object? sender, AppSettings settings) => PostRebuild();

    private void PostRebuild()
    {
        if (Interlocked.Exchange(ref _rebuildPosted, 1) == 1)
        {
            return;
        }

        Ui.Post(() =>
        {
            Interlocked.Exchange(ref _rebuildPosted, 0);
            Rebuild();
        });
    }

    /// <summary>All entries again, from the last widget to the first (macOS puts a new entry to the left of the others).</summary>
    private void Rebuild()
    {
        var widgets = _wanted ? WidgetEngine.Widgets : [];
        var order = widgets.Select(widget => widget.Id).ToList();
        if (!order.SequenceEqual(_order))
        {
            MacStatusItems.RemoveAll();
            _drawnDark.Clear();
            _order = order;
        }

        foreach (var widget in widgets.Reverse())
        {
            Set(widget, WidgetEngine.ReadingOf(widget.Id));
        }
    }

    private void Set(Widget widget, WidgetReading? reading)
    {
        // light or dark as the menu bar draws this entry (it follows the wallpaper too), else as the system says
        var dark = Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Dark;
        try
        {
            MacStatusItems.Ensure(widget.Id);
            dark = MacStatusItems.IsDark(widget.Id) ?? dark;
        }
        catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException or System.Runtime.InteropServices.MarshalDirectiveException)
        {
            Core.Infrastructure.Log.Error("The menu bar entry could not be read", exception);
        }

        _drawnDark[widget.Id] = dark;
        if (widget.Look.Visual != WidgetVisual.Text && reading is not null && reading.Status != WidgetStatus.Paused)
        {
            SetPicture(widget, reading, dark);
            return;
        }

        var segments = (reading?.Segments ?? [new ReadingSegment(widget.Look.Label.Length > 0 ? widget.Look.Label : "…", WidgetColor.Muted)])
            .Select(segment => new MenuBarSegment(segment.Text, segment.Color == WidgetColor.Default ? null : Rgb(WidgetPalette.ColorOf(segment.Color, dark))))
            .ToList();
        var icon = reading?.Icon is { Length: > 0 } own && WidgetIcons.Find(own) is not null ? own : widget.Look.Icon;
        var png = widget.Look.ShowIcon && icon.Length > 0 ? Icon(icon) : null;
        try
        {
            MacStatusItems.Set(widget.Id, png, segments, reading?.Tooltip ?? widget.Name, SettingsService.Get().FontSize + 1);
        }
        catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException or System.Runtime.InteropServices.MarshalDirectiveException)
        {
            Core.Infrastructure.Log.Error("The menu bar entry could not be set", exception);
        }
    }

    /// <summary>The widget drawn as the bar draws it (plain, without a background of its own), 22 points high, at twice the size.</summary>
    private static void SetPicture(Widget widget, WidgetReading reading, bool dark)
    {
        const double height = 22;
        var chip = new WidgetChip { Dark = dark };
        // the bar's font, at most 12; the chip takes the height it needs (three values on top of each other, a ring, an own font size) and is
        // made smaller to fit the 22 points of the menu bar – never cut
        chip.Show(widget, reading, WidgetEngine.HistoryOf(widget.Id), WidgetStyle.Plain, Math.Min(SettingsService.Get().FontSize, 12));
        chip.MinHeight = 0;
        chip.Padding = new Thickness(2, 1);
        var box = new Avalonia.Controls.Viewbox { Child = chip, Stretch = Avalonia.Media.Stretch.Uniform, StretchDirection = Avalonia.Media.StretchDirection.DownOnly, Height = height };
        box.Measure(new Size(double.PositiveInfinity, height));
        var width = Math.Ceiling(Math.Max(8, box.DesiredSize.Width));
        box.Arrange(new Rect(0, 0, width, height));
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)(width * 2), (int)(height * 2)), new Vector(192, 192));
        bitmap.Render(box);
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        try
        {
            MacStatusItems.SetImage(widget.Id, stream.ToArray(), width, height, reading.Tooltip.Length > 0 ? reading.Tooltip : widget.Name);
        }
        catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException or System.Runtime.InteropServices.MarshalDirectiveException)
        {
            Core.Infrastructure.Log.Error("The menu bar entry could not be set", exception);
        }
    }

    private static (double, double, double) Rgb(Color color) => (color.R / 255.0, color.G / 255.0, color.B / 255.0);

    /// <summary>The icon as a template image: black on transparent, 32 × 32 pixels for 16 points.</summary>
    private byte[] Icon(string name)
    {
        if (_icons.TryGetValue(name, out var cached))
        {
            return cached;
        }

        var icon = new MatIcon { Icon = name, Size = 32, StrokeWidth = 2.2, Foreground = new SolidColorBrush(new Color(255, 0, 0, 0)) };
        icon.Measure(new Size(32, 32));
        icon.Arrange(new Rect(0, 0, 32, 32));
        using var bitmap = new RenderTargetBitmap(new PixelSize(32, 32), new Vector(96, 96));
        bitmap.Render(icon);
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return _icons[name] = stream.ToArray();
    }

    private void OnClicked(Guid id, bool isRight, double x, double y)
    {
        // points with the origin at the bottom left of the main screen → pixels from the top left, like Avalonia's screens
        var screens = App.Instance.MainWindow?.Screens;
        var primary = screens?.Primary;
        var scaling = primary?.Scaling ?? 2;
        var menuBar = primary is null ? (int)(24 * scaling) : Math.Max((int)(24 * scaling), primary.WorkingArea.Y - primary.Bounds.Y);
        var pixelX = (int)(x * scaling);
        var anchor = new BarAnchor(new PixelRect(pixelX - (int)(30 * scaling), 0, (int)(60 * scaling), menuBar), BarAtTop: true);
        Ui.Post(() => _clicked(id, isRight, anchor));
    }
}
