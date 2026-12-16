using System.Collections.Concurrent;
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
/// One widget as the bar shows it – ONE code base for the task bar, the floating bar, the menu bar of macOS (as a picture), the previews of the
/// pages and the list: its icon, its label and its values in the widget's control – side by side as text, on top of each other, as curves,
/// as bars, as rings or as a switch – each value in its colour (amber / red past a threshold), a red dot when nothing answers. Numbers keep
/// their width (the widest the scale allows, never narrower while the app runs), so a value going from 9 to 10 does not push its neighbours.
/// As a chip (soft background, rounded), plain, or on the widget's own background. Light or dark by the bar it sits on (<see cref="Dark"/>).
/// </summary>
internal sealed class WidgetChip : Border
{
    /// <summary>The widest each value of each widget was while the app runs (by widget, its version and the place of the value).</summary>
    private static readonly ConcurrentDictionary<(Guid, DateTimeOffset, WidgetVisual, int, double), double> Widths = new();

    private readonly MatIcon _icon = new() { Size = 16 };
    private readonly Border _dot = new() { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, -1, -3, 0), IsVisible = false };
    private readonly TextBlock _label = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _content = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private Widget? _widget;
    private WidgetReading? _reading;
    private IReadOnlyList<HistoryPoint> _history = [];
    private WidgetStyle _style = WidgetStyle.Chip;
    private double _barFontSize = 12;
    private bool? _dark;
    private bool _isHovered;

    public WidgetChip()
    {
        _row.Children.Add(new Panel { Children = { _icon, _dot }, VerticalAlignment = VerticalAlignment.Center });
        _row.Children.Add(_label);
        _row.Children.Add(_content);
        Child = _row;
        VerticalAlignment = VerticalAlignment.Center;
        Cursor = new Cursor(StandardCursorType.Hand);
        PointerEntered += (_, _) =>
        {
            _isHovered = true;
            ApplyFrame();
        };
        PointerExited += (_, _) =>
        {
            _isHovered = false;
            ApplyFrame();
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
            if (_dark == value)
            {
                return; // the bar is placed again every few seconds: nothing to draw again
            }

            _dark = value;
            Apply();
        }
    }

    /// <summary>The curve of a widget shown as a curve (null for the other controls).</summary>
    public HistoryChart? Sparkline => Find<HistoryChart>();

    /// <summary>The bars of a widget shown as bars (tests).</summary>
    public ValueBars? Bars => Find<ValueBars>();

    /// <summary>The rings of a widget shown as rings (tests).</summary>
    public IReadOnlyList<ValueGauge> Gauges => _content.GetVisualDescendantsOf<ValueGauge>();

    /// <summary>The flows of an energy widget: the dots between sun, home and grid (tests).</summary>
    public IReadOnlyList<FlowDots> FlowDots => _content.GetVisualDescendantsOf<FlowDots>();

    /// <summary>The switch of a widget shown as a switch (tests).</summary>
    public SwitchPill? Switch => Find<SwitchPill>();

    /// <summary>The texts of the values as shown, each with the width it keeps (tests).</summary>
    public IReadOnlyList<TextBlock> ValueTexts => _content.GetVisualDescendantsOf<TextBlock>().Where(text => text.Tag is "value").ToList();

    /// <summary>Shows a widget with its reading and curves, in the style and size of the bar.</summary>
    public void Show(Widget widget, WidgetReading? reading, IReadOnlyList<HistoryPoint> history, WidgetStyle style, double fontSize)
    {
        _widget = widget;
        _reading = reading ?? new WidgetReading
        {
            WidgetId = widget.Id,
            Segments = [new ReadingSegment(widget.Look.Label.Length > 0 ? widget.Look.Label : "…", WidgetColor.Muted)],
            Values = widget.Values.Select(value => new ValueReading { Label = value.Label, Text = "…", Color = WidgetColor.Muted, Status = WidgetStatus.Unknown }).ToList(),
        };
        _history = history;
        _style = style;
        _barFontSize = fontSize;
        Apply();
    }

    private T? Find<T>() where T : Control => _content.GetVisualDescendantsOf<T>().FirstOrDefault();

    private double FontSize => _widget?.Look.FontSize is > 0 and var own ? own : _barFontSize;

    private void Apply()
    {
        if (_widget is not { } widget || _reading is not { } reading)
        {
            return;
        }

        var dark = _dark ?? WidgetPalette.IsDark(this);
        var look = widget.Look;
        var paused = reading.Status == WidgetStatus.Paused;
        var icon = reading.Icon.Length > 0 && WidgetIcons.Find(reading.Icon) is not null ? reading.Icon : look.Icon;
        _icon.Icon = icon;
        _icon.IsVisible = look.ShowIcon && icon.Length > 0;
        _icon.Size = Math.Round(FontSize * 1.3);
        _icon.Foreground = WidgetPalette.Brush(paused ? WidgetColor.Muted : look.IconColor, dark);
        _dot.IsVisible = reading.Status is WidgetStatus.Error;
        _dot.Background = WidgetPalette.StatusBrush(reading.Status, dark);
        _dot.Margin = _icon.IsVisible ? new Thickness(0, -1, -3, 0) : new Thickness(0);
        _label.Text = look.Label;
        _label.IsVisible = look.Label.Length > 0 && !(paused && reading.Values.Count == 0);
        _label.FontSize = FontSize;
        _label.Foreground = WidgetPalette.Brush(paused ? WidgetColor.Muted : look.LabelColor, dark);
        _row.Spacing = look.Compact ? 5 : 7;
        _content.Spacing = look.Compact ? 5 : 7;
        _content.Children.Clear();

        var values = reading.Values.Select((value, index) => (Value: value, Index: index)).Where(item => item.Value.ShowInBar).ToList();
        if (paused || values.Count == 0)
        {
            // a paused widget (or one whose values all stay in the window) shows its text in grey
            foreach (var segment in reading.Segments.Where(segment => segment.Text != look.Label))
            {
                _content.Children.Add(TextOf(segment.Text, WidgetColor.Muted, FontSize, look.Bold, dark));
            }
        }
        else
        {
            switch (look.Visual)
            {
                case WidgetVisual.Stacked:
                    _content.Children.Add(Stacked(widget, values, dark));
                    break;
                case WidgetVisual.Graph:
                    AddGraph(widget, values, dark);
                    break;
                case WidgetVisual.Bars:
                    AddBars(widget, values, dark);
                    break;
                case WidgetVisual.Gauge:
                    AddGauges(widget, values, dark);
                    break;
                case WidgetVisual.Switch:
                    AddSwitch(widget, values, dark);
                    break;
                case WidgetVisual.Flow:
                    AddFlow(widget, values, dark);
                    break;
                default:
                    foreach (var (value, index) in values)
                    {
                        _content.Children.Add(ValueItem(widget, value, index, FontSize, dark));
                    }

                    break;
            }
        }

        AutomationProperties.SetName(this, $"{widget.Name}: {reading.Text}");
        ApplyFrame();
    }

    /// <summary>
    /// The energy dashboard in the bar: the sun, the home and the grid with dots running between them in the colour of what flows (faster for
    /// more), the charge of the battery – each number keeping its width. Without a flow (no answer yet) the values as text.
    /// </summary>
    private void AddFlow(Widget widget, IReadOnlyList<(ValueReading Value, int Index)> values, bool dark)
    {
        if (_reading?.Energy is not { } flow)
        {
            foreach (var (value, index) in values)
            {
                _content.Children.Add(ValueItem(widget, value, index, FontSize, dark));
            }

            return;
        }

        var figures = flow.HasLive ? flow.Now : flow.Today;
        var total = figures.SolarToHome + figures.SolarToGrid + figures.SolarToBattery + figures.GridToHome + figures.GridToBattery + figures.BatteryToHome + figures.BatteryToGrid;
        var spacing = _content.Spacing;
        _content.Spacing = 3;
        // the nodes are the values of the energy dashboard; a value of another source follows them as text
        var energy = values.Where(item => item.Value.Energy is not null).ToList();
        Control? Node(string label, string icon)
        {
            if (energy.FirstOrDefault(item => item.Value.Label == label) is not { Value: not null } found)
            {
                return null;
            }

            var color = WidgetFormat.SeriesColor(found.Value, found.Index);
            var node = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            node.Children.Add(new MatIcon { Icon = icon, Size = Math.Round(FontSize * 1.15), Foreground = WidgetPalette.Brush(color, dark), VerticalAlignment = VerticalAlignment.Center });
            node.Children.Add(ValueItem(widget, found.Value, found.Index, FontSize, dark));
            return node;
        }

        Control Dots(double amount, int direction, WidgetColor color)
        {
            var dots = new FlowDots { Width = Math.Round(FontSize * 1.6), Height = FontSize, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0) };
            dots.Show(amount > 0.0005 ? direction : 0, FlowClock.Speed(amount, total), WidgetPalette.ColorOf(color, dark));
            return dots;
        }

        var solar = Node("Solar", "sun");
        var home = Node(T("Haus", "Home"), "home");
        var grid = Node(T("Netz", "Grid"), "plug");
        var battery = Node(T("Akku", "Battery"), figures.BatteryIn > figures.BatteryOut ? "battery-charging" : "battery");
        if (solar is not null)
        {
            _content.Children.Add(solar);
            if (home is not null)
            {
                _content.Children.Add(Dots(figures.SolarToHome, 1, WidgetColor.Amber));
            }
        }

        if (home is not null)
        {
            _content.Children.Add(home);
        }

        if (grid is not null)
        {
            if (home is not null || solar is not null)
            {
                // drawn from the grid (the dots run left, blue), or fed into it (they run right, violet) – the same sign as the value "Netz"
                var net = figures.GridImport - figures.GridExport;
                _content.Children.Add(net >= 0 ? Dots(figures.GridImport, -1, WidgetColor.Blue) : Dots(figures.GridExport, 1, WidgetColor.Violet));
            }

            _content.Children.Add(grid);
        }

        if (battery is not null)
        {
            battery.Margin = new Thickness(6, 0, 0, 0);
            _content.Children.Add(battery);
        }

        var others = _content.Children.Count == 0 ? values : values.Where(item => item.Value.Energy is null).ToList();
        foreach (var (value, index) in others)
        {
            var item = ValueItem(widget, value, index, FontSize, dark);
            item.Margin = new Thickness(spacing, 0, 0, 0);
            _content.Children.Add(item);
        }
    }

    /// <summary>A value as text: its icon, its label when wanted, the text in its colour keeping its width.</summary>
    private Control ValueItem(Widget widget, ValueReading value, int index, double size, bool dark, bool stacked = false)
    {
        var color = WidgetFormat.DisplayColor(value, widget.Look, index, chart: false);
        var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = stacked ? 3 : 4, VerticalAlignment = VerticalAlignment.Center };
        if (value.Icon.Length > 0)
        {
            item.Children.Add(new MatIcon { Icon = value.Icon, Size = Math.Round(size * 1.05), Foreground = WidgetPalette.Brush(value.Status == WidgetStatus.Error ? WidgetColor.Muted : WidgetFormat.SeriesColor(value, index), dark), VerticalAlignment = VerticalAlignment.Center });
        }

        if (value.ShowLabel && value.Label.Length > 0)
        {
            item.Children.Add(new TextBlock { Text = value.Label, FontSize = size, Foreground = WidgetPalette.Brush(WidgetColor.Muted, dark), VerticalAlignment = VerticalAlignment.Center });
        }

        var text = TextOf(value.Text, color, size, widget.Look.Bold, dark);
        text.Tag = "value";
        KeepWidth(widget, value, index, text, size);
        item.Children.Add(text);
        return item;
    }

    /// <summary>The values on top of each other in small text (at most three lines), each right-aligned in the width it keeps.</summary>
    private Control Stacked(Widget widget, IReadOnlyList<(ValueReading Value, int Index)> values, bool dark)
    {
        var size = Math.Max(8.5, Math.Round(FontSize * (values.Count > 2 ? 0.68 : 0.8) * 2) / 2);
        var lines = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (value, index) in values.Take(3))
        {
            var line = ValueItem(widget, value, index, size, dark, stacked: true);
            line.HorizontalAlignment = HorizontalAlignment.Right;
            lines.Children.Add(line);
        }

        return lines;
    }

    private void AddGraph(Widget widget, IReadOnlyList<(ValueReading Value, int Index)> values, bool dark)
    {
        var look = widget.Look;
        var chart = new HistoryChart { IsCompact = true, Width = look.ChartWidth, Height = Math.Round(FontSize * 1.75), VerticalAlignment = VerticalAlignment.Center, Dark = dark };
        // the curves of the values shown in the bar (a value only for the window has none here, and no say in the scale)
        var series = values.Select(item => new ChartSeries(item.Value.Key, WidgetFormat.SeriesColor(item.Value, item.Index), item.Value.Max is null ? null : item.Value.Min, item.Value.Max)).ToList();
        chart.Show(_history, series, values[0].Value.Unit, look.GraphStyle, look.Thickness, look.SharedScale && SameUnit(values), look.GraphPoints, look.TrackColor);
        if (look.TextPlacement == TextPlacement.Inside)
        {
            var overlay = values.Count == 1
                ? ValueItem(widget, values[0].Value, values[0].Index, Math.Max(8.5, FontSize * 0.85), dark, stacked: true)
                : Stacked(widget, values, dark);
            overlay.HorizontalAlignment = HorizontalAlignment.Right;
            overlay.VerticalAlignment = VerticalAlignment.Center;
            overlay.Margin = new Thickness(0, 0, 3, 0);
            _content.Children.Add(new Panel { Children = { chart, overlay }, VerticalAlignment = VerticalAlignment.Center });
            return;
        }

        _content.Children.Add(chart);
        AddTextBeside(widget, values, dark);
    }

    private void AddBars(Widget widget, IReadOnlyList<(ValueReading Value, int Index)> values, bool dark)
    {
        var look = widget.Look;
        var track = TrackOf(look, dark);
        var bars = new ValueBars { Width = look.ChartWidth, VerticalAlignment = VerticalAlignment.Center };
        bars.Show(values.Select(item => (ValueScale.Fraction(item.Value, _history),
            WidgetPalette.ColorOf(WidgetFormat.DisplayColor(item.Value, look, item.Index, chart: true), dark))).ToList(), track, Math.Max(1, look.Thickness));
        if (look.TextPlacement == TextPlacement.Inside && values.Count == 1)
        {
            var text = ValueItem(widget, values[0].Value, values[0].Index, Math.Max(8.5, FontSize * 0.8), dark, stacked: true);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            _content.Children.Add(new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { text, bars } });
            return;
        }

        _content.Children.Add(bars);
        AddTextBeside(widget, values, dark);
    }

    private void AddGauges(Widget widget, IReadOnlyList<(ValueReading Value, int Index)> values, bool dark)
    {
        var look = widget.Look;
        var size = Math.Round(FontSize * 1.85);
        var track = TrackOf(look, dark);
        foreach (var (value, index) in values.Take(4))
        {
            var gauge = new ValueGauge { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
            var number = look.TextPlacement == TextPlacement.Inside && value.Number is { } shown ? WidgetFormat.Number(shown, 0) : "";
            gauge.Show(ValueScale.Fraction(value, _history), WidgetPalette.ColorOf(WidgetFormat.DisplayColor(value, look, index, chart: true), dark), track,
                Math.Max(1.5, look.Thickness), number, WidgetPalette.Brush(look.TextColor, dark));
            _content.Children.Add(gauge);
            if (look.TextPlacement == TextPlacement.Beside)
            {
                _content.Children.Add(ValueItem(widget, value, index, FontSize, dark));
            }
        }
    }

    private void AddSwitch(Widget widget, IReadOnlyList<(ValueReading Value, int Index)> values, bool dark)
    {
        var look = widget.Look;
        var (value, index) = values.FirstOrDefault(item => item.Value.Entities.Count > 0
                                                            && (item.Value.Entities[0].IsFritzBox || Core.Business.HomeAssistantEntities.CanSwitch(item.Value.Entities[0].Domain)));
        value ??= values[0].Value;
        var entity = value.Entities.FirstOrDefault();
        var on = WidgetPalette.ColorOf(WidgetFormat.SeriesColor(value, index), dark);
        var pill = new SwitchPill { Width = Math.Round(FontSize * 2.4), Height = Math.Round(FontSize * 1.35), VerticalAlignment = VerticalAlignment.Center };
        pill.Show(entity?.IsOn == true, entity?.IsAvailable ?? false, on, TrackOf(look, dark, strong: true), WidgetPalette.ColorOf(WidgetColor.Default, !dark));
        AutomationProperties.SetName(pill, entity?.IsOn == true ? T("an", "on") : T("aus", "off"));
        _content.Children.Add(pill);
        if (look.TextPlacement == TextPlacement.Beside)
        {
            _content.Children.Add(ValueItem(widget, value, index, FontSize, dark));
        }
    }

    /// <summary>The text of curves and bars beside them: one value as it is, several on top of each other.</summary>
    private void AddTextBeside(Widget widget, IReadOnlyList<(ValueReading Value, int Index)> values, bool dark)
    {
        if (widget.Look.TextPlacement != TextPlacement.Beside)
        {
            return;
        }

        _content.Children.Add(values.Count == 1 ? ValueItem(widget, values[0].Value, values[0].Index, FontSize, dark) : Stacked(widget, values, dark));
    }

    private static bool SameUnit(IReadOnlyList<(ValueReading Value, int Index)> values) => values.Select(item => item.Value.Unit).Distinct().Count() <= 1;

    /// <summary>The ground of bars, rings, a switch: the widget's colour, else the text colour of the bar, faint.</summary>
    private static Color TrackOf(WidgetLook look, bool dark, bool strong = false)
    {
        if (look.TrackColor.IsNone)
        {
            return default;
        }

        var color = WidgetPalette.ColorOf(look.TrackColor, WidgetColor.Default, dark);
        return look.TrackColor.IsDefault ? new Color(strong ? (byte)70 : (byte)38, color.R, color.G, color.B) : color;
    }

    private static TextBlock TextOf(string text, WidgetColor color, double size, bool bold, bool dark) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        Foreground = WidgetPalette.Brush(color, dark),
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Right,
        FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") },
    };

    /// <summary>
    /// The width a value keeps: the widest text its scale allows ("100 %"), the digits asked for, and the widest it was while the app runs –
    /// so the widgets next to it stay where they are.
    /// </summary>
    private void KeepWidth(Widget widget, ValueReading value, int index, TextBlock text, double size)
    {
        var key = (widget.Id, widget.UpdateDate, widget.Look.Visual, index, size);
        if (Widths.Count > 4000)
        {
            Widths.Clear(); // old versions of widgets pile up over days: start again
        }

        var reserved = Widths.TryGetValue(key, out var known) ? known : 0;
        foreach (var sample in new[] { value.WidestText, value.MinWidth > 0 ? new string('0', value.MinWidth) : "" }.Where(sample => sample.Length > 0))
        {
            var probe = new TextBlock { Text = sample, FontSize = size, FontWeight = text.FontWeight, FontFeatures = text.FontFeatures };
            probe.Measure(Size.Infinity);
            reserved = Math.Max(reserved, Math.Ceiling(probe.DesiredSize.Width));
        }

        text.MinWidth = reserved;
        text.SizeChanged += (_, e) =>
        {
            if (value.Status != WidgetStatus.Error && e.NewSize.Width > (Widths.TryGetValue(key, out var widest) ? widest : 0))
            {
                Widths[key] = Math.Ceiling(e.NewSize.Width);
            }
        };
    }

    private void ApplyFrame()
    {
        var dark = _dark ?? WidgetPalette.IsDark(this);
        var look = _widget?.Look;
        var compact = look?.Compact == true;
        var background = look?.Background ?? WidgetColor.Default;
        if (!background.IsDefault && !background.IsNone)
        {
            var color = WidgetPalette.ColorOf(background, dark);
            Background = _isHovered ? WidgetPalette.Faint(color, (byte)Math.Min(255, color.A * 0.85)) : WidgetPalette.Faint(color, color.A);
            BorderThickness = new Thickness(0);
            CornerRadius = new CornerRadius(7);
            Padding = new Thickness(compact ? 8 : 10, 3, compact ? 9 : 11, 3);
        }
        else if (_style == WidgetStyle.Chip && !background.IsNone)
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

        MinHeight = Math.Round(_barFontSize * 2.3);
    }
}

/// <summary>The visual children of a control of a type (the chip's parts for the tests).</summary>
internal static class VisualSearch
{
    public static IReadOnlyList<T> GetVisualDescendantsOf<T>(this Control control) where T : Control
    {
        var found = new List<T>();
        var queue = new Queue<Control>([control]);
        while (queue.Count > 0)
        {
            var next = queue.Dequeue();
            if (next is T match && !ReferenceEquals(next, control))
            {
                found.Add(match);
            }

            IEnumerable<Control> children = next switch
            {
                Panel panel => panel.Children,
                Decorator { Child: { } child } => [child],
                ContentControl { Content: Control content } => [content],
                _ => [],
            };
            foreach (var child in children)
            {
                queue.Enqueue(child);
            }
        }

        return found;
    }
}
