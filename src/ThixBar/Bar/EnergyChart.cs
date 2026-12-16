using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Rendering;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>What the chart of the day shows: the power curve of today, or the energy of every hour.</summary>
internal enum EnergyChartView
{
    Power,
    Hours,
}

/// <summary>
/// The course of today under the energy flow, like the monitors of solar systems and Home Assistant's energy dashboard: "Leistung heute" (the power
/// curve from midnight on a 0–24 h axis: the sun, the home, the grid, the battery and its charge) or "Energie je Stunde" (stacked bars: what the
/// home used from where above zero, where energy went below zero), a legend, and the key figures of today (Autarkie, Eigenverbrauch, Ertrag,
/// Bezug, Einspeisung – those that apply).
/// </summary>
internal sealed class EnergyDayView : StackPanel
{
    private readonly ToggleButton _power = new() { Content = T("Leistung heute", "Power today"), Padding = new Thickness(12, 4) };
    private readonly ToggleButton _hours = new() { Content = T("Energie je Stunde", "Energy per hour"), Padding = new Thickness(12, 4) };
    private readonly EnergyDayChart _chart = new() { Height = 190 };
    private readonly WrapPanel _legend = new() { Orientation = Orientation.Horizontal };
    private readonly Grid _kpis = new() { ColumnSpacing = 4 };
    private readonly Border _divider = new Border { Height = 1, Margin = new Thickness(0, 2, 0, 0) }.Use(Border.BackgroundProperty, "Mat.Border");
    private EnergyFlow? _flow;
    private EnergyChartView? _chosen;

    public EnergyDayView()
    {
        Spacing = 8;
        AutomationProperties.SetName(_power, T("Leistung heute", "Power today"));
        AutomationProperties.SetName(_hours, T("Energie je Stunde", "Energy per hour"));
        _power.Click += (_, _) => Choose(EnergyChartView.Power);
        _hours.Click += (_, _) => Choose(EnergyChartView.Hours);
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _power, _hours } });
        Children.Add(_chart);
        Children.Add(_legend);
        Children.Add(_divider);
        Children.Add(_kpis);
    }

    /// <summary>Whether there is a course of today to show (a curve of the power sensors or the energy of an hour).</summary>
    public static bool CanShow(EnergyFlow flow) => flow.Day is { } day && (HasCurve(day) || day.Hours.Count > 0);

    public EnergyChartView View => _chart.View;

    /// <summary>The view "Leistung heute" is offered (the dashboard has power sensors with a curve).</summary>
    public bool OffersPower => _power.IsVisible;

    public bool OffersHours => _hours.IsVisible;

    public EnergyDayChart Chart => _chart;

    /// <summary>The switch of the views (tests).</summary>
    public ToggleButton PowerButton => _power;

    public ToggleButton HoursButton => _hours;

    /// <summary>The key figures as they read ("Autarkie 71 %", tests and screen readers).</summary>
    public IReadOnlyList<string> KpiTexts => _kpis.Children.OfType<Control>().Select(AutomationProperties.GetName).OfType<string>().ToList();

    public IReadOnlyList<string> LegendTexts => _legend.Children.OfType<Control>().Select(AutomationProperties.GetName).OfType<string>().ToList();

    public void Choose(EnergyChartView view)
    {
        _chosen = view;
        Draw();
    }

    public void Show(EnergyFlow flow)
    {
        _flow = flow;
        Draw();
    }

    private static bool HasCurve(EnergyDay day) => day.Curve.Count(point => point.Home is not null) >= 2;

    private void Draw()
    {
        if (_flow is not { Day: { } day } flow)
        {
            return;
        }

        // the choice of the person while its data exist, else what there is
        var hasCurve = HasCurve(day);
        var hasHours = day.Hours.Count > 0;
        var view = hasCurve && (_chosen != EnergyChartView.Hours || !hasHours) ? EnergyChartView.Power : EnergyChartView.Hours;
        _power.IsVisible = hasCurve;
        _hours.IsVisible = hasHours;
        _power.IsChecked = view == EnergyChartView.Power;
        _hours.IsChecked = view == EnergyChartView.Hours;
        _chart.Show(flow, day, view);
        var dark = WidgetPalette.IsDark(this);
        ShowLegend(day, view, dark);
        ShowKpis(flow);
    }

    private void ShowLegend(EnergyDay day, EnergyChartView view, bool dark)
    {
        _legend.Children.Clear();
        var entries = new List<(string Name, Color Color, bool Line)>();
        Color Of(WidgetColor color) => WidgetPalette.ColorOf(color, dark);
        if (view == EnergyChartView.Power)
        {
            var curve = day.Curve;
            if (curve.Any(point => point.Solar is not null))
            {
                entries.Add(("Solar", Of(WidgetColor.Amber), false));
            }

            entries.Add((T("Haus", "Home"), Of(WidgetColor.Accent), true));
            // the grid by what it did today: drawing (above zero), feeding in (below)
            if (curve.Any(point => point.Grid > 0.0005))
            {
                entries.Add((T("Bezug", "Grid import"), Of(WidgetColor.Blue), false));
            }

            if (curve.Any(point => point.Grid < -0.0005))
            {
                entries.Add((T("Einspeisung", "Grid export"), Of(WidgetColor.Violet), false));
            }

            if (curve.Any(point => point.Battery is not null))
            {
                entries.Add((T("Akku", "Battery"), Of(WidgetColor.Teal), false));
            }

            if (curve.Any(point => point.BatteryLevel is not null))
            {
                entries.Add((T("Ladestand", "Charge"), Of(WidgetColor.Teal), true));
            }
        }
        else
        {
            var hours = day.Hours.Select(hour => hour.Figures).ToList();
            void Add(string name, Color color, Func<EnergyFigures, double> amount)
            {
                if (hours.Any(figures => amount(figures) > 0.0005))
                {
                    entries.Add((name, color, false));
                }
            }

            Add("Solar", Of(WidgetColor.Amber), figures => figures.SolarToHome);
            Add(T("Akku", "Battery"), Of(WidgetColor.Teal), figures => figures.BatteryToHome);
            Add(T("Netz", "Grid"), Of(WidgetColor.Blue), figures => figures.GridToHome);
            Add(T("Einspeisung", "Grid export"), Of(WidgetColor.Violet), figures => figures.GridExport);
            Add(T("In den Akku", "Into the battery"), EnergyDayChart.Half(Of(WidgetColor.Teal)), figures => figures.BatteryIn);
        }

        foreach (var (name, color, line) in entries)
        {
            var swatch = new Border
            {
                Width = line ? 12 : 10,
                Height = line ? 3 : 10,
                CornerRadius = new CornerRadius(line ? 1.5 : 3),
                Background = new ImmutableSolidColorBrush(color),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var text = new TextBlock { Text = name, FontSize = MatTokens.Type.FsXs, VerticalAlignment = VerticalAlignment.Center }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            var entry = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 0, 12, 2), Children = { swatch, text } };
            AutomationProperties.SetName(entry, name);
            _legend.Children.Add(entry);
        }

        _legend.IsVisible = entries.Count > 0;
    }

    private void ShowKpis(EnergyFlow flow)
    {
        _kpis.Children.Clear();
        _kpis.ColumnDefinitions.Clear();
        var kpis = EnergyDashboard.TodayKpis(flow);
        for (var index = 0; index < kpis.Count; index++)
        {
            // each as wide as its words, the room left shared between them (the first on the left, the last on the right)
            if (index > 0)
            {
                _kpis.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            }

            _kpis.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            var label = new TextBlock { Text = kpis[index].Label, FontSize = MatTokens.Type.FsXs, TextTrimming = TextTrimming.CharacterEllipsis }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            var value = new TextBlock
            {
                Text = kpis[index].Value,
                FontSize = MatTokens.Type.FsMd,
                FontWeight = FontWeight.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") },
            };
            var cell = new StackPanel { Spacing = 1, Children = { label, value } };
            AutomationProperties.SetName(cell, $"{kpis[index].Label} {kpis[index].Value}");
            // the labels are EnergyDashboard.TodayKpis' words (core): the same pairs here
            ToolTip.SetTip(cell, kpis[index].Label switch
            {
                var word when word == T("Autarkie", "Self-sufficiency") => T("Anteil des Verbrauchs heute, der nicht aus dem Netz kam", "Share of today’s consumption that did not come from the grid"),
                var word when word == T("Eigenverbrauch", "Self-consumption") => T("Anteil des Solarertrags heute, der im Haus oder im Akku blieb", "Share of today’s solar production that stayed in the home or the battery"),
                var word when word == T("Ertrag", "Solar production") => T("Solarertrag heute", "Solar production today"),
                var word when word == T("Bezug", "Grid import") => T("Aus dem Netz bezogen heute", "Drawn from the grid today"),
                _ => T("Ins Netz eingespeist heute", "Fed into the grid today"),
            });
            Grid.SetColumn(cell, index * 2);
            _kpis.Children.Add(cell);
        }

        _kpis.IsVisible = kpis.Count > 0;
        _divider.IsVisible = kpis.Count > 0;
    }
}

/// <summary>
/// The chart of the day: the power curve (kW on the left, the battery's charge 0–100 % on the right, dashed) or stacked bars per hour (kWh), on an
/// axis from midnight to midnight (23 or 25 hours when the clocks change). The pointer shows a line and every value of that moment or hour.
/// </summary>
internal sealed class EnergyDayChart : Control, ICustomHitTest
{
    /// <summary>Two points of the curve further apart than this are not joined (the recorder was off).</summary>
    private static readonly TimeSpan Gap = TimeSpan.FromMinutes(12);

    private EnergyFlow? _flow;
    private EnergyDay? _day;
    private EnergyChartView _view;
    private double? _hoverX;

    static EnergyDayChart()
    {
        AffectsRender<EnergyDayChart>(BoundsProperty);
    }

    public EnergyChartView View => _view;

    /// <summary>The values under the pointer in words ("14:35 · Solar 3,41 kW · Haus 0,82 kW …"); empty: the pointer is not on a value.</summary>
    public string HoverText { get; private set; } = "";

    /// <summary>The points of the curve or the hours drawn (tests).</summary>
    public int Count => _day is null ? 0 : _view == EnergyChartView.Power ? _day.Curve.Count : _day.Hours.Count;

    /// <summary>A colour half as strong (the energy that went into the battery).</summary>
    public static Color Half(Color color) => new((byte)(color.A / 2), color.R, color.G, color.B);

    public void Show(EnergyFlow flow, EnergyDay day, EnergyChartView view)
    {
        _flow = flow;
        _day = day;
        _view = view;
        HoverText = _hoverX is { } x ? TextAt(x) : "";
        InvalidateVisual();
    }

    /// <summary>The pointer at <paramref name="x"/> (null: it left).</summary>
    public void HoverAt(double? x)
    {
        _hoverX = x;
        HoverText = x is { } at ? TextAt(at) : "";
        InvalidateVisual();
    }

    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        HoverAt(e.GetPosition(this).X);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        HoverAt(null);
    }

    // ---- Where things are ---------------------------------------------------------------------------------------------

    private bool HasLevel => _view == EnergyChartView.Power && _day is { } day && day.Curve.Any(point => point.BatteryLevel is not null);

    private Rect Area() => new(48, 6, Math.Max(1, Bounds.Width - 48 - (HasLevel ? 34 : 6)), Math.Max(1, Bounds.Height - 6 - 20));

    private double Fraction(DateTimeOffset time)
    {
        var day = _day!;
        var length = (day.End - day.Start).TotalSeconds;
        return length <= 0 ? 0 : Math.Clamp((time - day.Start).TotalSeconds / length, 0, 1);
    }

    private int Slots => _day is { } day ? Math.Max(1, (int)Math.Round((day.End - day.Start).TotalHours)) : 24;

    private int SlotOf(EnergyHour hour) => (int)Math.Floor((hour.Start - _day!.Start).TotalHours + 1e-6);

    /// <summary>Where a moment is on the axis (tests: the pointer there).</summary>
    internal double XOf(DateTimeOffset time) => _day is null ? 0 : Area().Left + Area().Width * Fraction(time);

    /// <summary>The point of the curve nearest to <paramref name="x"/> (null: none within ten minutes).</summary>
    private EnergyPoint? PointAt(double x)
    {
        if (_day is not { } day || day.Curve.Count == 0)
        {
            return null;
        }

        var area = Area();
        var time = day.Start + (day.End - day.Start) * Math.Clamp((x - area.Left) / area.Width, 0, 1);
        var nearest = day.Curve.MinBy(point => Math.Abs((point.Time - time).TotalSeconds))!;
        return Math.Abs((nearest.Time - time).TotalMinutes) <= 10 ? nearest : null;
    }

    private EnergyHour? HourAt(double x)
    {
        if (_day is not { } day)
        {
            return null;
        }

        var area = Area();
        var slot = (int)Math.Floor((x - area.Left) / (area.Width / Slots));
        return day.Hours.FirstOrDefault(hour => SlotOf(hour) == slot);
    }

    private string TextAt(double x) => _view == EnergyChartView.Power
        ? PointAt(x) is { } point ? EnergyDashboard.PointText(point) : ""
        : HourAt(x) is { } hour ? EnergyDashboard.HourText(hour) : "";

    // ---- Drawing --------------------------------------------------------------------------------------------------------

    public override void Render(DrawingContext context)
    {
        if (_day is not { } day || Bounds.Width < 60 || Bounds.Height < 40)
        {
            return;
        }

        var dark = WidgetPalette.IsDark(this);
        if (_view == EnergyChartView.Power)
        {
            RenderPower(context, day, dark);
        }
        else
        {
            RenderHours(context, day, dark);
        }

        DrawTimes(context, day, dark);
        DrawHover(context, dark);
    }

    private void RenderPower(DrawingContext context, EnergyDay day, bool dark)
    {
        Color Of(WidgetColor color) => WidgetPalette.ColorOf(color, dark);
        var curve = day.Curve;
        var values = curve.SelectMany(point => new[] { point.Solar, point.Grid, point.Battery, point.Home }).OfType<double>().ToList();
        var (low, high, step) = Scale(values.DefaultIfEmpty(0).Min(), values.DefaultIfEmpty(1).Max());
        var area = Area();
        double Y(double value) => area.Bottom - area.Height * (value - low) / (high - low);
        DrawScale(context, area, low, high, step, "kW", Y, dark);

        if (HasLevel)
        {
            var label = WidgetPalette.Brush(WidgetColor.Muted, dark);
            foreach (var level in new[] { 0, 50, 100 })
            {
                var text = ChartPaint.Text(this, $"{level} %", 10.5, label);
                context.DrawText(text, new Point(area.Right + 6, area.Bottom - area.Height * level / 100 - text.Height / 2));
            }
        }

        double X(EnergyPoint point) => area.Left + area.Width * Fraction(point.Time);
        DrawArea(context, curve, point => point.Solar, X, Y, Of(WidgetColor.Amber), 85);
        DrawArea(context, curve, point => point.Grid is { } grid ? Math.Max(0, grid) : null, X, Y, Of(WidgetColor.Blue), 80);
        DrawArea(context, curve, point => point.Grid is { } grid ? Math.Min(0, grid) : null, X, Y, Of(WidgetColor.Violet), 80);
        DrawArea(context, curve, point => point.Battery, X, Y, Of(WidgetColor.Teal), 70);
        DrawLine(context, curve, point => point.Home, X, Y, new Pen(new ImmutableSolidColorBrush(Of(WidgetColor.Accent)), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round));
        if (HasLevel)
        {
            var dashed = new Pen(new ImmutableSolidColorBrush(Of(WidgetColor.Teal)), 1.5, new ImmutableDashStyle([3, 2.5], 0), PenLineCap.Flat, PenLineJoin.Round);
            DrawLine(context, curve, point => point.BatteryLevel, X, level => area.Bottom - area.Height * Math.Clamp(level, 0, 100) / 100, dashed);
        }

        if (_hoverX is { } x && PointAt(x) is { } hovered)
        {
            var at = X(hovered);
            var pen = new Pen(WidgetPalette.Faint(Of(WidgetColor.Muted), 160), 1);
            context.DrawLine(pen, new Point(Math.Round(at) + 0.5, area.Top), new Point(Math.Round(at) + 0.5, area.Bottom));
            foreach (var (value, color) in new[] { (hovered.Solar, WidgetColor.Amber), (hovered.Home, WidgetColor.Accent), (hovered.Grid, hovered.Grid < 0 ? WidgetColor.Violet : WidgetColor.Blue), (hovered.Battery, WidgetColor.Teal) })
            {
                if (value is { } shown)
                {
                    context.DrawEllipse(new ImmutableSolidColorBrush(Of(color)), null, new Point(at, Y(shown)), 3, 3);
                }
            }
        }
    }

    private void RenderHours(DrawingContext context, EnergyDay day, bool dark)
    {
        Color Of(WidgetColor color) => WidgetPalette.ColorOf(color, dark);
        var hours = day.Hours;
        var up = hours.Select(hour => hour.Figures.SolarToHome + hour.Figures.BatteryToHome + hour.Figures.GridToHome).DefaultIfEmpty(0).Max();
        var down = hours.Select(hour => hour.Figures.GridExport + hour.Figures.BatteryIn).DefaultIfEmpty(0).Max();
        var (low, high, step) = Scale(-down, up);
        var area = Area();
        double Y(double value) => area.Bottom - area.Height * (value - low) / (high - low);
        DrawScale(context, area, low, high, step, "kWh", Y, dark);

        var slot = area.Width / Slots;
        var width = Math.Max(1, slot * 0.68);
        var hovered = _hoverX is { } x ? HourAt(x) : null;
        if (hovered is not null)
        {
            var left = area.Left + slot * SlotOf(hovered);
            context.DrawRectangle(WidgetPalette.Faint(Of(WidgetColor.Default), 18), null, new Rect(left, area.Top, slot, area.Height), 2, 2);
        }

        foreach (var hour in hours)
        {
            var index = SlotOf(hour);
            if (index < 0 || index >= Slots)
            {
                continue;
            }

            var left = area.Left + slot * index + (slot - width) / 2;
            var figures = hour.Figures;
            Stack(context, left, width, Y, 1, [(figures.SolarToHome, Of(WidgetColor.Amber)), (figures.BatteryToHome, Of(WidgetColor.Teal)), (figures.GridToHome, Of(WidgetColor.Blue))]);
            Stack(context, left, width, Y, -1, [(figures.GridExport, Of(WidgetColor.Violet)), (figures.BatteryIn, Half(Of(WidgetColor.Teal)))]);
        }
    }

    /// <summary>The parts of a bar on top of each other from zero, up (1) or down (−1); the outermost part has round corners.</summary>
    private static void Stack(DrawingContext context, double left, double width, Func<double, double> y, int direction, IReadOnlyList<(double Amount, Color Color)> parts)
    {
        var shown = parts.Where(part => part.Amount > 0.0005).ToList();
        var sum = 0.0;
        for (var index = 0; index < shown.Count; index++)
        {
            var (amount, color) = shown[index];
            var from = y(direction * sum);
            sum += amount;
            var to = y(direction * sum);
            var rect = new Rect(left, Math.Min(from, to), width, Math.Max(0.8, Math.Abs(to - from)));
            var brush = new ImmutableSolidColorBrush(color);
            if (index == shown.Count - 1)
            {
                context.DrawGeometry(brush, null, ChartPaint.BarGeometry(rect, 2, direction > 0 ? DataEnd.Top : DataEnd.Bottom));
            }
            else
            {
                context.DrawRectangle(brush, null, rect);
            }
        }
    }

    /// <summary>A filled area between zero and the values (its line on top where it is not zero), broken where nothing was measured.</summary>
    private static void DrawArea(DrawingContext context, IReadOnlyList<EnergyPoint> curve, Func<EnergyPoint, double?> value, Func<EnergyPoint, double> x, Func<double, double> y, Color color, byte alpha)
    {
        var fill = new ImmutableSolidColorBrush(new Color(alpha, color.R, color.G, color.B));
        var pen = new Pen(new ImmutableSolidColorBrush(color), 1.2, lineJoin: PenLineJoin.Round);
        foreach (var run in Runs(curve, value))
        {
            if (run.Count < 2 || run.All(point => Math.Abs(value(point)!.Value) < 0.0005))
            {
                continue;
            }

            var shape = new StreamGeometry();
            using (var stream = shape.Open())
            {
                stream.BeginFigure(new Point(x(run[0]), y(0)), true);
                foreach (var point in run)
                {
                    stream.LineTo(new Point(x(point), y(value(point)!.Value)));
                }

                stream.LineTo(new Point(x(run[^1]), y(0)));
                stream.EndFigure(true);
            }

            context.DrawGeometry(fill, null, shape);

            // the line only where there is something (not along zero)
            var line = new StreamGeometry();
            using (var stream = line.Open())
            {
                var open = false;
                for (var index = 1; index < run.Count; index++)
                {
                    var (before, after) = (value(run[index - 1])!.Value, value(run[index])!.Value);
                    if (Math.Abs(before) < 0.0005 && Math.Abs(after) < 0.0005)
                    {
                        if (open)
                        {
                            stream.EndFigure(false);
                            open = false;
                        }

                        continue;
                    }

                    if (!open)
                    {
                        stream.BeginFigure(new Point(x(run[index - 1]), y(before)), false);
                        open = true;
                    }

                    stream.LineTo(new Point(x(run[index]), y(after)));
                }

                if (open)
                {
                    stream.EndFigure(false);
                }
            }

            context.DrawGeometry(null, pen, line);
        }
    }

    private static void DrawLine(DrawingContext context, IReadOnlyList<EnergyPoint> curve, Func<EnergyPoint, double?> value, Func<EnergyPoint, double> x, Func<double, double> y, Pen pen)
    {
        foreach (var run in Runs(curve, value).Where(run => run.Count >= 2))
        {
            var line = new StreamGeometry();
            using (var stream = line.Open())
            {
                stream.BeginFigure(new Point(x(run[0]), y(value(run[0])!.Value)), false);
                foreach (var point in run.Skip(1))
                {
                    stream.LineTo(new Point(x(point), y(value(point)!.Value)));
                }

                stream.EndFigure(false);
            }

            context.DrawGeometry(null, pen, line);
        }
    }

    /// <summary>The runs of points with a value and no gap between them.</summary>
    private static IEnumerable<List<EnergyPoint>> Runs(IReadOnlyList<EnergyPoint> curve, Func<EnergyPoint, double?> value)
    {
        var run = new List<EnergyPoint>();
        foreach (var point in curve)
        {
            if (value(point) is null || run.Count > 0 && point.Time - run[^1].Time > Gap)
            {
                if (run.Count > 0)
                {
                    yield return run;
                }

                run = [];
            }

            if (value(point) is not null)
            {
                run.Add(point);
            }
        }

        if (run.Count > 0)
        {
            yield return run;
        }
    }

    /// <summary>The lines of the scale and their numbers on the left, the zero line a little stronger.</summary>
    private void DrawScale(DrawingContext context, Rect area, double low, double high, double step, string unit, Func<double, double> y, bool dark)
    {
        var ink = WidgetPalette.ColorOf(WidgetColor.Default, dark);
        var grid = new Pen(WidgetPalette.Faint(ink, 24), 1);
        var zero = new Pen(WidgetPalette.Faint(ink, 70), 1);
        var label = WidgetPalette.Brush(WidgetColor.Muted, dark);
        // as many decimals as the step has (2,5 kW; 0,25 kWh)
        var decimals = Enumerable.Range(0, 3).First(places => Math.Abs(step * Math.Pow(10, places) - Math.Round(step * Math.Pow(10, places))) < 1e-6 || places == 2);
        var steps = (int)Math.Round((high - low) / step);
        for (var index = 0; index <= steps; index++)
        {
            var value = low + step * index;
            var at = Math.Round(y(value)) + 0.5;
            var isZero = Math.Abs(value) < step / 2;
            context.DrawLine(isZero ? zero : grid, new Point(area.Left, at), new Point(area.Right, at));
            var number = isZero ? "0" : (value < 0 ? "−" : "") + WidgetFormat.Number(Math.Abs(value), Math.Abs(value - Math.Round(value)) < 1e-9 ? 0 : decimals);
            var text = ChartPaint.Text(this, $"{number} {unit}", 10.5, label);
            context.DrawText(text, new Point(area.Left - text.Width - 6, at - text.Height / 2));
        }
    }

    /// <summary>The times below: midnight, 6, 12, 18 hours later and the next midnight ("24:00").</summary>
    private void DrawTimes(DrawingContext context, EnergyDay day, bool dark)
    {
        var area = Area();
        var label = WidgetPalette.Brush(WidgetColor.Muted, dark);
        var tick = new Pen(WidgetPalette.Faint(WidgetPalette.ColorOf(WidgetColor.Default, dark), 60), 1);
        var length = (day.End - day.Start).TotalHours;
        foreach (var hours in new[] { 0, 6, 12, 18, length })
        {
            var time = day.Start.AddHours(hours);
            var x = area.Left + area.Width * Math.Clamp(hours / length, 0, 1);
            var text = ChartPaint.Text(this, hours >= length - 0.01 ? "24:00" : time.ToLocalTime().ToString("HH:mm", WidgetFormat.Culture), 10.5, label);
            context.DrawLine(tick, new Point(Math.Round(x) + 0.5, area.Bottom), new Point(Math.Round(x) + 0.5, area.Bottom + 3));
            context.DrawText(text, new Point(Math.Clamp(x - text.Width / 2, area.Left, Math.Max(area.Left, area.Right - text.Width)), area.Bottom + 4));
        }
    }

    /// <summary>The box with the values under the pointer: the time (or hour) on top, a line per value with its colour.</summary>
    private void DrawHover(DrawingContext context, bool dark)
    {
        if (_hoverX is not { } x || HoverText.Length == 0)
        {
            return;
        }

        var lines = HoverText.Split(" · ");
        var ink = ChartPaint.Brush(this, "Mat.Text");
        var texts = lines.Select((line, index) => ChartPaint.Text(this, line, 11.5, ink, index == 0 ? FontWeight.SemiBold : FontWeight.Normal)).ToList();
        const double swatch = 12;
        var width = texts.Max(text => text.Width) + swatch + 18;
        var lineHeight = texts[0].Height + 1;
        var height = lineHeight * texts.Count + 10;
        var area = Area();
        var left = x + 12 + width <= Bounds.Width ? x + 12 : Math.Max(0, x - 12 - width);
        var box = new Rect(left, area.Top + 2, width, height);
        context.DrawRectangle(ChartPaint.Brush(this, "Mat.Surface"), new Pen(ChartPaint.Brush(this, "Mat.Border"), 1), box, 6, 6);
        for (var index = 0; index < texts.Count; index++)
        {
            var top = box.Top + 5 + lineHeight * index;
            if (index > 0 && ColorOfLine(lines[index]) is { } color)
            {
                var tint = WidgetPalette.ColorOf(color, dark);
                if (IsGerman ? lines[index].StartsWith("in den Akku", StringComparison.Ordinal) : lines[index].StartsWith("into the battery", StringComparison.OrdinalIgnoreCase))
                {
                    tint = Half(tint);
                }

                context.DrawRectangle(new ImmutableSolidColorBrush(tint), null, new Rect(box.Left + 9, top + (lineHeight - 8) / 2, 8, 8), 2, 2);
            }

            context.DrawText(texts[index], new Point(box.Left + 9 + (index > 0 ? swatch : 0), top));
        }
    }

    /// <summary>The colour of a line of the box by what it names (the words of EnergyDashboard in the language in force).</summary>
    private static WidgetColor? ColorOfLine(string line) => !IsGerman ? EnglishColorOfLine(line) : line switch
    {
        _ when line.StartsWith("Solar", StringComparison.Ordinal) || line.StartsWith("aus Solar", StringComparison.Ordinal) => WidgetColor.Amber,
        _ when line.StartsWith("Haus", StringComparison.Ordinal) || line.StartsWith("Verbrauch", StringComparison.Ordinal) => WidgetColor.Accent,
        _ when line.StartsWith("Bezug", StringComparison.Ordinal) || line.StartsWith("aus dem Netz", StringComparison.Ordinal) => WidgetColor.Blue,
        _ when line.StartsWith("Einspeisung", StringComparison.Ordinal) => WidgetColor.Violet,
        _ when line.Contains("Akku", StringComparison.Ordinal) || line.StartsWith("Ladestand", StringComparison.Ordinal) => WidgetColor.Teal,
        _ => null,
    };

    /// <summary>The colour of an English line ("Solar 3.41 kW", "Home …", "Grid import …", "from the grid …", "Grid export …", "Battery …", "Charge …").</summary>
    private static WidgetColor? EnglishColorOfLine(string line)
    {
        bool Starts(string word) => line.StartsWith(word, StringComparison.OrdinalIgnoreCase);
        bool Has(string word) => line.Contains(word, StringComparison.OrdinalIgnoreCase);
        return Starts("solar") || Starts("from solar") ? WidgetColor.Amber
            : Starts("home") || Starts("consumption") ? WidgetColor.Accent
            : Starts("grid import") || Starts("from the grid") ? WidgetColor.Blue
            : Starts("grid export") ? WidgetColor.Violet
            : Has("battery") || Starts("charge") ? WidgetColor.Teal
            : null;
    }

    /// <summary>A scale with round steps (1, 2, 2.5, 5 × 10ⁿ) from at most 0 to at least 0, about five steps.</summary>
    internal static (double Low, double High, double Step) Scale(double min, double max)
    {
        min = Math.Min(0, min);
        max = Math.Max(0, max);
        if (max - min < 0.001)
        {
            max = min + 1;
        }

        var rough = (max - min) / 5;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var step = new[] { 1, 2, 2.5, 5, 10 }.Select(factor => factor * magnitude).First(candidate => candidate >= rough - 1e-9);
        var low = Math.Floor(min / step + 1e-9) * step;
        var high = Math.Ceiling(max / step - 1e-9) * step;
        return (low, Math.Max(high, low + step), step);
    }
}
