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
/// The widgets in the menu bar of macOS: one entry each (MacStatusItems), with its icon as a template image (the menu bar colours it like its
/// own), its text in the menu bar's font and the colours of the widget (the plain text in the menu bar's own colour), the tooltip. Follows the
/// engine; a click opens the widget's window under the entry, a right click its menu.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class MenuBarHost : IDisposable
{
    private readonly Action<Guid, bool, BarAnchor> _clicked;
    private readonly Dictionary<string, byte[]> _icons = [];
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
            _order = order;
        }

        foreach (var widget in widgets.Reverse())
        {
            Set(widget, WidgetEngine.ReadingOf(widget.Id));
        }
    }

    private void Set(Widget widget, WidgetReading? reading)
    {
        var dark = Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Dark;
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
