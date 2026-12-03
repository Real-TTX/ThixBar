using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// One widget as the bar shows it – ONE code base for the task bar, the floating bar, the previews of the pages and the list: its icon, its
/// text in parts with their colours ("↓ 124,6 Mbit/s" green, "↑ 23,8 Mbit/s" blue), the small curve when wanted, a red dot when the source does
/// not answer. As a chip (soft background, rounded) or plain. Light or dark by the bar it sits on (<see cref="Dark"/>), not by the window.
/// </summary>
internal sealed class WidgetChip : Border
{
    private readonly MatIcon _icon = new() { Size = 16 };
    private readonly StackPanel _texts = new() { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
    private readonly HistoryChart _sparkline = new() { IsCompact = true, Width = 34, Height = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _dot = new() { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, -1, -3, 0), IsVisible = false };
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private Widget? _widget;
    private WidgetReading? _reading;
    private WidgetStyle _style = WidgetStyle.Chip;
    private double _fontSize = 12;
    private bool? _dark;
    private bool _isHovered;

    public WidgetChip()
    {
        _row.Children.Add(new Panel { Children = { _icon, _dot }, VerticalAlignment = VerticalAlignment.Center });
        _row.Children.Add(_texts);
        _row.Children.Add(_sparkline);
        Child = _row;
        VerticalAlignment = VerticalAlignment.Center;
        Cursor = new Cursor(StandardCursorType.Hand);
        PointerEntered += (_, _) =>
        {
            _isHovered = true;
            ApplyLook();
        };
        PointerExited += (_, _) =>
        {
            _isHovered = false;
            ApplyLook();
        };
        ActualThemeVariantChanged += (_, _) => Apply();
    }

    public Widget? Widget => _widget;

    public WidgetReading? Reading => _reading;

    /// <summary>The text of the chip (tests, accessibility).</summary>
    public string Text => _reading?.Text ?? "";

    /// <summary>Dark task bar (true), light (false), or by the theme of the control (null).</summary>
    public bool? Dark
    {
        get => _dark;
        set
        {
            _dark = value;
            Apply();
        }
    }

    public HistoryChart Sparkline => _sparkline;

    /// <summary>Shows a widget with its reading and curve, in the style and size of the bar.</summary>
    public void Show(Widget widget, WidgetReading? reading, IReadOnlyList<HistoryPoint> history, WidgetStyle style, double fontSize)
    {
        _widget = widget;
        _reading = reading ?? new WidgetReading { WidgetId = widget.Id, Segments = [new ReadingSegment(widget.Look.Label.Length > 0 ? widget.Look.Label : "…", WidgetColor.Muted)] };
        _style = style;
        _fontSize = fontSize;
        _sparkline.Show(history, widget.Look.ValueColor, widget.Look.SecondColor, _reading.Unit);
        _sparkline.IsVisible = widget.Look.ShowSparkline && history.Count(point => point.Value is not null) >= 2;
        Apply();
    }

    private void Apply()
    {
        if (_widget is not { } widget || _reading is not { } reading)
        {
            return;
        }

        var dark = _dark ?? WidgetPalette.IsDark(this);
        var look = widget.Look;
        var icon = reading.Icon.Length > 0 && WidgetIcons.Find(reading.Icon) is not null ? reading.Icon : look.Icon;
        _icon.Icon = icon;
        _icon.IsVisible = look.ShowIcon && icon.Length > 0;
        _icon.Size = Math.Round(_fontSize * 1.3);
        _icon.Foreground = WidgetPalette.Brush(reading.Status == WidgetStatus.Paused ? WidgetColor.Muted : look.IconColor == WidgetColor.Default ? WidgetColor.Default : look.IconColor, dark);
        _dot.IsVisible = reading.Status is WidgetStatus.Error;
        _dot.Background = WidgetPalette.StatusBrush(reading.Status, dark);
        if (!_icon.IsVisible && _dot.IsVisible)
        {
            _dot.Margin = new Thickness(0);
        }

        _texts.Spacing = look.Compact ? 5 : 7;
        _row.Spacing = look.Compact ? 5 : 7;
        _texts.Children.Clear();
        foreach (var segment in reading.Segments)
        {
            _texts.Children.Add(new TextBlock
            {
                Text = segment.Text,
                FontSize = _fontSize,
                FontWeight = segment.Color == WidgetColor.Default && reading.Segments.Count > 1 ? FontWeight.Normal : FontWeight.SemiBold,
                Foreground = WidgetPalette.Brush(reading.Status == WidgetStatus.Paused ? WidgetColor.Muted : segment.Color, dark),
                VerticalAlignment = VerticalAlignment.Center,
                FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") },
            });
        }

        _sparkline.Dark = dark;
        AutomationProperties.SetName(this, $"{widget.Name}: {reading.Text}");
        ApplyLook();
    }

    private void ApplyLook()
    {
        var dark = _dark ?? WidgetPalette.IsDark(this);
        var compact = _widget?.Look.Compact == true;
        if (_style == WidgetStyle.Chip)
        {
            Background = WidgetPalette.ChipBackground(dark, _isHovered);
            BorderBrush = WidgetPalette.ChipBorder(dark);
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(7);
            Padding = new Thickness(compact ? 8 : 10, 3, compact ? 9 : 11, 3);
        }
        else
        {
            Background = _isHovered ? WidgetPalette.ChipBackground(dark, false) : null;
            BorderThickness = new Thickness(0);
            CornerRadius = new CornerRadius(5);
            Padding = new Thickness(6, 3);
        }

        MinHeight = Math.Round(_fontSize * 2.3);
    }
}
