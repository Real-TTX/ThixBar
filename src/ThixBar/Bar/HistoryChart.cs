using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>A curve of the chart: the key of its value in the points, its colour and the scale its value knows (null: by the values seen).</summary>
internal sealed record ChartSeries(string Key, WidgetColor Color, double? Min = null, double? Max = null);

/// <summary>
/// The curves of a widget's last values – one per value (download and upload, three sensors), each in its colour: small in the bar
/// (<see cref="IsCompact"/>: the last n values, no scale) or as the chart of its window (scale at the left, times below). As a line with a soft
/// area, a line, or columns; one scale for all or each its own; a value that knows its scale (percent) keeps it.
/// </summary>
internal sealed class HistoryChart : Control
{
    private IReadOnlyList<HistoryPoint> _points = [];
    private IReadOnlyList<ChartSeries> _series = [new("0", WidgetColor.Accent)];
    private GraphStyle _style = GraphStyle.Area;
    private double _thickness = 1.5;
    private bool _sharedScale = true;
    private int _maxPoints = WidgetEngine.HistoryLength;
    private WidgetColor _track;
    private string _unit = "";
    private bool? _dark;

    static HistoryChart()
    {
        AffectsRender<HistoryChart>(BoundsProperty);
    }

    /// <summary>The small curve of the bar: no scale, no times.</summary>
    public bool IsCompact { get; init; }

    public IReadOnlyList<HistoryPoint> Points => _points;

    public GraphStyle Style => _style;

    public int SeriesCount => _series.Count;

    /// <summary>The bar decides dark or light by the task bar, not by the window it is drawn in (null: by the control's theme).</summary>
    public bool? Dark
    {
        get => _dark;
        set
        {
            _dark = value;
            InvalidateVisual();
        }
    }

    public void Show(IReadOnlyList<HistoryPoint> points, IReadOnlyList<ChartSeries> series, string unit = "", GraphStyle style = GraphStyle.Area, double thickness = 1.5,
        bool sharedScale = true, int maxPoints = WidgetEngine.HistoryLength, WidgetColor track = default)
    {
        _points = points.Count > maxPoints ? points.Skip(points.Count - maxPoints).ToList() : points;
        _series = series.Count > 0 ? series : [new ChartSeries("0", WidgetColor.Accent)];
        _unit = unit;
        _style = style;
        _thickness = Math.Clamp(thickness, 0.5, 12);
        _sharedScale = sharedScale;
        _maxPoints = Math.Max(2, maxPoints);
        _track = track;
        InvalidateVisual();
    }

    /// <summary>Whether there is enough to draw (two values of one curve).</summary>
    public bool HasCurve => _series.Any(series => _points.Count(point => point[series.Key] is not null) >= 2);

    public override void Render(DrawingContext context)
    {
        var dark = _dark ?? WidgetPalette.IsDark(this);
        if (IsCompact && !_track.IsNone && Bounds.Width > 4)
        {
            var ground = WidgetPalette.ColorOf(_track, WidgetColor.Default, dark);
            context.DrawRectangle(_track.IsDefault ? WidgetPalette.Faint(ground, 20) : WidgetPalette.Faint(ground, ground.A), null, new Rect(Bounds.Size), 3, 3);
        }

        if (!HasCurve || Bounds.Width < 10 || Bounds.Height < 6)
        {
            if (!IsCompact)
            {
                var text = ChartPaint.Text(this, T("Noch keine Werte – die Kurve füllt sich mit jeder Messung.", "No values yet – the graph fills with every reading."), 12, WidgetPalette.Brush(WidgetColor.Muted, dark));
                context.DrawText(text, new Point((Bounds.Width - text.Width) / 2, (Bounds.Height - text.Height) / 2));
            }

            return;
        }

        var left = IsCompact ? 2.0 : _sharedScale ? 58.0 : 8.0;
        var bottom = IsCompact ? 2.0 : 20.0;
        var top = IsCompact ? 2.0 : 6.0;
        var right = IsCompact ? 2.0 : 6.0;
        var area = new Rect(left, top, Math.Max(1, Bounds.Width - left - right), Math.Max(1, Bounds.Height - bottom - top));
        var scales = Enumerable.Range(0, _series.Count).Select(ScaleOf).ToList();
        if (_sharedScale)
        {
            var shared = (scales.Min(scale => scale.Min), scales.Max(scale => scale.Max));
            if (!IsCompact)
            {
                shared = (Math.Min(0, shared.Item1), NiceMaximum(shared.Item2));
            }

            scales = scales.Select(_ => shared).ToList();
        }

        if (!IsCompact)
        {
            DrawScale(context, area, scales[0].Min, scales[0].Max, dark);
        }

        // the first value on top: draw from the last to the first
        for (var index = _series.Count - 1; index >= 0; index--)
        {
            var color = WidgetPalette.ColorOf(_series[index].Color, WidgetFormat.SeriesColors[index % WidgetFormat.SeriesColors.Count], dark);
            var values = _points.Select(point => point[_series[index].Key]).ToList();
            if (_style == GraphStyle.Columns)
            {
                DrawColumns(context, area, values, scales[index].Min, scales[index].Max, color, index, _series.Count);
            }
            else
            {
                DrawSeries(context, area, values, scales[index].Min, scales[index].Max, color, fill: _style == GraphStyle.Area);
            }
        }
    }

    /// <summary>The scale of a curve: what its value knows (0–100 %), else what was seen (from 0 when the values are not far from it).</summary>
    private (double Min, double Max) ScaleOf(int index)
    {
        var series = _series[index];
        var seen = _points.Select(point => point[series.Key]).OfType<double>().ToList();
        if (seen.Count == 0)
        {
            return (0, 1);
        }

        var low = seen.Min();
        var high = seen.Max();
        var max = series.Max ?? high;
        var min = series.Min ?? (series.Max is not null || _style == GraphStyle.Columns || low >= 0 && low < high * 0.5 ? Math.Min(0, low) : low - (high - low) * 0.2);
        if (series.Max is null && max - min < 0.0001)
        {
            max = min + Math.Max(1, Math.Abs(min) * 0.1);
        }

        return (min, Math.Max(max, min + 0.0001));
    }

    private void DrawSeries(DrawingContext context, Rect area, IReadOnlyList<double?> values, double min, double max, Color color, bool fill)
    {
        var points = new List<Point>();
        var slots = IsCompact ? Math.Max(values.Count, _maxPoints) : values.Count;
        var offset = slots - values.Count;
        for (var index = 0; index < values.Count; index++)
        {
            if (values[index] is { } value)
            {
                var x = area.Left + area.Width * (index + offset) / Math.Max(1, slots - 1);
                var y = area.Bottom - area.Height * (value - min) / (max - min);
                points.Add(new Point(x, Math.Clamp(y, area.Top, area.Bottom)));
            }
        }

        if (points.Count < 2)
        {
            return;
        }

        var line = new StreamGeometry();
        using (var stream = line.Open())
        {
            stream.BeginFigure(points[0], false);
            Smooth(stream, points);
            stream.EndFigure(false);
        }

        if (fill)
        {
            var shape = new StreamGeometry();
            using (var stream = shape.Open())
            {
                stream.BeginFigure(new Point(points[0].X, area.Bottom), true);
                stream.LineTo(points[0]);
                Smooth(stream, points);
                stream.LineTo(new Point(points[^1].X, area.Bottom));
                stream.EndFigure(true);
            }

            var strength = (byte)(IsCompact ? 90 : 110);
            var gradient = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(new Color(strength, color.R, color.G, color.B), 0), new GradientStop(new Color(IsCompact ? (byte)20 : (byte)0, color.R, color.G, color.B), 1) },
            };
            context.DrawGeometry(gradient, null, shape);
        }

        if (!IsCompact)
        {
            context.DrawEllipse(new SolidColorBrush(color), null, points[^1], 3.5, 3.5);
        }

        context.DrawGeometry(null, new Pen(new SolidColorBrush(color), IsCompact ? _thickness : Math.Max(2, _thickness), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
    }

    /// <summary>A column per value; several values side by side in each slot.</summary>
    private void DrawColumns(DrawingContext context, Rect area, IReadOnlyList<double?> values, double min, double max, Color color, int series, int seriesCount)
    {
        var slots = IsCompact ? Math.Max(values.Count, _maxPoints) : values.Count;
        var offset = slots - values.Count;
        var slot = area.Width / Math.Max(1, slots);
        var gap = slot > 3 ? 1 : 0;
        var width = Math.Max(0.6, (slot - gap) / seriesCount);
        var brush = new SolidColorBrush(color);
        var zero = area.Bottom - area.Height * (Math.Clamp(0, min, max) - min) / (max - min);
        for (var index = 0; index < values.Count; index++)
        {
            if (values[index] is not { } value)
            {
                continue;
            }

            var y = Math.Clamp(area.Bottom - area.Height * (value - min) / (max - min), area.Top, area.Bottom);
            var x = area.Left + slot * (index + offset) + width * series;
            var height = Math.Max(1, Math.Abs(zero - y));
            context.DrawRectangle(brush, null, new Rect(x, Math.Min(y, zero), width, height), IsCompact ? 0.5 : 1.5, IsCompact ? 0.5 : 1.5);
        }
    }

    /// <summary>A soft curve through the points (Catmull-Rom as Bézier, never overshooting much).</summary>
    private static void Smooth(StreamGeometryContext stream, IReadOnlyList<Point> points)
    {
        for (var index = 0; index < points.Count - 1; index++)
        {
            var p0 = points[Math.Max(0, index - 1)];
            var p1 = points[index];
            var p2 = points[index + 1];
            var p3 = points[Math.Min(points.Count - 1, index + 2)];
            var c1 = new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6);
            var c2 = new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6);
            stream.CubicBezierTo(c1, c2, p2);
        }
    }

    private void DrawScale(DrawingContext context, Rect area, double min, double max, bool dark)
    {
        var grid = new Pen(WidgetPalette.Faint(WidgetPalette.ColorOf(WidgetColor.Default, dark), 26), 1);
        var label = WidgetPalette.Brush(WidgetColor.Muted, dark);
        for (var step = 0; step <= 4; step++)
        {
            var value = min + (max - min) * step / 4;
            var y = Math.Round(area.Bottom - area.Height * step / 4) + 0.5;
            context.DrawLine(grid, new Point(area.Left, y), new Point(area.Right, y));
            if (_sharedScale)
            {
                var text = ChartPaint.Text(this, $"{WidgetFormat.Number(value, max - min < 10 ? 1 : 0)} {_unit}".Trim(), 11, label);
                context.DrawText(text, new Point(area.Left - text.Width - 8, y - text.Height / 2));
            }
        }

        if (_points.Count > 1)
        {
            foreach (var (point, align) in new[] { (_points[0], 0.0), (_points[^1], 1.0) })
            {
                var text = ChartPaint.Text(this, point.Time.ToLocalTime().ToString("HH:mm:ss", WidgetFormat.Culture), 11, label);
                context.DrawText(text, new Point(area.Left + (area.Width - text.Width) * align, area.Bottom + 4));
            }
        }
    }

    /// <summary>A round top of the scale (1, 2, 2.5, 5 × 10ⁿ).</summary>
    private static double NiceMaximum(double value)
    {
        if (value <= 0)
        {
            return 1;
        }

        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(value)));
        foreach (var step in new[] { 1, 2, 2.5, 5, 10 })
        {
            if (value <= step * magnitude + 1e-9)
            {
                return step * magnitude;
            }
        }

        return 10 * magnitude;
    }
}
