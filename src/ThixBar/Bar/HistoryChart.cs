using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// The curve of a widget's last values: as a small line in the bar (<see cref="IsCompact"/>), or as a chart in the widget's window with a soft
/// area under each line, the scale at the left and the times below. One or two series (download / upload) in the widget's colours.
/// </summary>
internal sealed class HistoryChart : Control
{
    private IReadOnlyList<HistoryPoint> _points = [];
    private WidgetColor _firstColor = WidgetColor.Accent;
    private WidgetColor _secondColor = WidgetColor.Blue;
    private string _unit = "";
    private bool? _dark;

    static HistoryChart()
    {
        AffectsRender<HistoryChart>(BoundsProperty);
    }

    /// <summary>The small line of the bar: no scale, no area.</summary>
    public bool IsCompact { get; init; }

    public IReadOnlyList<HistoryPoint> Points => _points;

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

    public void Show(IReadOnlyList<HistoryPoint> points, WidgetColor first, WidgetColor second, string unit)
    {
        _points = points;
        _firstColor = first == WidgetColor.Default ? WidgetColor.Accent : first;
        _secondColor = second == WidgetColor.Default ? WidgetColor.Blue : second;
        _unit = unit;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var dark = _dark ?? WidgetPalette.IsDark(this);
        var values = _points.Where(point => point.Value is not null).ToList();
        if (values.Count < 2 || Bounds.Width < 10 || Bounds.Height < 6)
        {
            if (!IsCompact)
            {
                var text = ChartPaint.Text(this, "Noch keine Werte – die Kurve füllt sich mit jeder Messung.", 12, WidgetPalette.Brush(WidgetColor.Muted, dark));
                context.DrawText(text, new Point((Bounds.Width - text.Width) / 2, (Bounds.Height - text.Height) / 2));
            }

            return;
        }

        var hasSecond = _points.Any(point => point.Value2 is not null);
        var max = _points.Max(point => Math.Max(point.Value ?? 0, point.Value2 ?? 0));
        var min = IsCompact ? _points.Min(point => Math.Min(point.Value ?? max, point.Value2 ?? max)) : 0;
        if (!IsCompact)
        {
            max = NiceMaximum(max);
            min = Math.Min(0, _points.Min(point => Math.Min(point.Value ?? 0, point.Value2 ?? 0)));
        }

        if (max - min < 0.0001)
        {
            max = min + 1;
        }

        var left = IsCompact ? 1.0 : 58.0;
        var bottom = IsCompact ? 1.0 : 20.0;
        var area = new Rect(left, IsCompact ? 1 : 6, Math.Max(1, Bounds.Width - left - (IsCompact ? 1 : 6)), Math.Max(1, Bounds.Height - bottom - (IsCompact ? 1 : 6)));
        if (!IsCompact)
        {
            DrawScale(context, area, min, max, dark);
        }

        if (hasSecond)
        {
            DrawSeries(context, area, _points.Select(point => point.Value2).ToList(), min, max, WidgetPalette.ColorOf(_secondColor, dark));
        }

        DrawSeries(context, area, _points.Select(point => point.Value).ToList(), min, max, WidgetPalette.ColorOf(_firstColor, dark));
    }

    private void DrawSeries(DrawingContext context, Rect area, IReadOnlyList<double?> values, double min, double max, Color color)
    {
        var points = new List<Point>();
        for (var index = 0; index < values.Count; index++)
        {
            if (values[index] is { } value)
            {
                var x = area.Left + area.Width * index / Math.Max(1, values.Count - 1);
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

        if (!IsCompact)
        {
            var fill = new StreamGeometry();
            using (var stream = fill.Open())
            {
                stream.BeginFigure(new Point(points[0].X, area.Bottom), true);
                stream.LineTo(points[0]);
                Smooth(stream, points);
                stream.LineTo(new Point(points[^1].X, area.Bottom));
                stream.EndFigure(true);
            }

            var gradient = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(new Color(110, color.R, color.G, color.B), 0), new GradientStop(new Color(0, color.R, color.G, color.B), 1) },
            };
            context.DrawGeometry(gradient, null, fill);
            context.DrawEllipse(new SolidColorBrush(color), null, points[^1], 3.5, 3.5);
        }

        context.DrawGeometry(null, new Pen(new SolidColorBrush(color), IsCompact ? 1.5 : 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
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
            var text = ChartPaint.Text(this, $"{WidgetFormat.Number(value, max - min < 10 ? 1 : 0)} {_unit}".Trim(), 11, label);
            context.DrawText(text, new Point(area.Left - text.Width - 8, y - text.Height / 2));
        }

        if (_points.Count > 1)
        {
            foreach (var (point, align) in new[] { (_points[0], 0.0), (_points[^1], 1.0) })
            {
                var text = ChartPaint.Text(this, point.Time.ToLocalTime().ToString("HH:mm:ss", WidgetFormat.German), 11, label);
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
            if (value <= step * magnitude)
            {
                return step * magnitude;
            }
        }

        return 10 * magnitude;
    }
}
