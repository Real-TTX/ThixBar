using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>How full a value is on its scale: 0–1 (the top is the value's own, else the largest of its curve, else the value itself).</summary>
internal static class ValueScale
{
    public static double Fraction(ValueReading value, IReadOnlyList<HistoryPoint> history, int index)
    {
        if (value.Number is not { } number)
        {
            return 0;
        }

        var max = value.Max ?? history.Select(point => point[index]).OfType<double>().DefaultIfEmpty(number).Max();
        max = Math.Max(max, value.Max is null ? number : max);
        var min = value.Min;
        return max - min < 1e-9 ? number > min ? 1 : 0 : Math.Clamp((number - min) / (max - min), 0, 1);
    }
}

/// <summary>A bar per value, on top of each other (download over upload, one per drive): the ground and the filled part in the value's colour.</summary>
internal sealed class ValueBars : Control
{
    private IReadOnlyList<(double Fraction, Color Fill)> _bars = [];
    private Color _track;
    private double _thickness = 4;

    static ValueBars()
    {
        AffectsRender<ValueBars>(BoundsProperty);
    }

    public int Count => _bars.Count;

    public IReadOnlyList<double> Fractions => _bars.Select(bar => bar.Fraction).ToList();

    public void Show(IReadOnlyList<(double Fraction, Color Fill)> bars, Color track, double thickness)
    {
        _bars = bars;
        _track = track;
        _thickness = Math.Clamp(thickness, 1, 12);
        Height = Math.Max(_thickness, bars.Count * _thickness + Math.Max(0, bars.Count - 1) * Gap);
        InvalidateVisual();
    }

    private double Gap => _thickness >= 4 ? 2 : 1.5;

    public override void Render(DrawingContext context)
    {
        var radius = _thickness / 2;
        var height = _bars.Count * _thickness + Math.Max(0, _bars.Count - 1) * Gap;
        var y = Math.Max(0, (Bounds.Height - height) / 2);
        foreach (var (fraction, fill) in _bars)
        {
            var whole = new Rect(0, y, Bounds.Width, _thickness);
            if (_track.A > 0)
            {
                context.DrawRectangle(new SolidColorBrush(_track), null, whole, radius, radius);
            }

            if (fraction > 0)
            {
                context.DrawRectangle(new SolidColorBrush(fill), null, new Rect(0, y, Math.Max(_thickness, Bounds.Width * fraction), _thickness), radius, radius);
            }

            y += _thickness + Gap;
        }
    }
}

/// <summary>A ring (gauge) of a value: the ground, the arc of how full it is, and – when wanted – the number in it.</summary>
internal sealed class ValueGauge : Control
{
    private double _fraction;
    private Color _fill;
    private Color _track;
    private double _thickness = 3;
    private string _text = "";
    private IBrush? _textBrush;

    static ValueGauge()
    {
        AffectsRender<ValueGauge>(BoundsProperty);
    }

    public double Fraction => _fraction;

    public string Text => _text;

    public void Show(double fraction, Color fill, Color track, double thickness, string text, IBrush? textBrush)
    {
        _fraction = Math.Clamp(fraction, 0, 1);
        _fill = fill;
        _track = track;
        _thickness = Math.Clamp(thickness, 1, 8);
        _text = text;
        _textBrush = textBrush;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = (size - _thickness) / 2;
        if (radius <= 1)
        {
            return;
        }

        if (_track.A > 0)
        {
            context.DrawEllipse(null, new Pen(new SolidColorBrush(_track), _thickness), center, radius, radius);
        }

        if (_fraction >= 0.999)
        {
            context.DrawEllipse(null, new Pen(new SolidColorBrush(_fill), _thickness), center, radius, radius);
        }
        else if (_fraction > 0.001)
        {
            var angle = _fraction * 2 * Math.PI;
            var start = new Point(center.X, center.Y - radius);
            var end = new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle));
            var arc = new StreamGeometry();
            using (var stream = arc.Open())
            {
                stream.BeginFigure(start, false);
                stream.ArcTo(end, new Size(radius, radius), 0, _fraction > 0.5, SweepDirection.Clockwise);
                stream.EndFigure(false);
            }

            context.DrawGeometry(null, new Pen(new SolidColorBrush(_fill), _thickness, lineCap: PenLineCap.Round), arc);
        }

        if (_text.Length > 0)
        {
            var text = ChartPaint.Text(this, _text, Math.Max(7, size * 0.34), _textBrush, FontWeight.SemiBold);
            context.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
        }
    }
}

/// <summary>A switch in the bar (an entity of Home Assistant): the track in the value's colour when on, the knob left or right.</summary>
internal sealed class SwitchPill : Control
{
    private bool _isOn;
    private bool _isAvailable = true;
    private Color _on;
    private Color _off;
    private Color _knob;

    static SwitchPill()
    {
        AffectsRender<SwitchPill>(BoundsProperty);
    }

    public bool IsOn => _isOn;

    public void Show(bool isOn, bool isAvailable, Color on, Color off, Color knob)
    {
        _isOn = isOn;
        _isAvailable = isAvailable;
        _on = on;
        _off = off;
        _knob = knob;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var height = Math.Min(Bounds.Height, Bounds.Width / 1.8);
        var track = new Rect(0, (Bounds.Height - height) / 2, height * 1.8, height);
        var color = _isOn && _isAvailable ? _on : _off;
        context.DrawRectangle(new SolidColorBrush(color), null, track, height / 2, height / 2);
        var knobRadius = height / 2 - 2;
        var x = _isOn ? track.Right - height / 2 : track.Left + height / 2;
        context.DrawEllipse(new SolidColorBrush(_knob, _isAvailable ? 1 : 0.6), null, new Point(x, track.Center.Y), knobRadius, knobRadius);
    }
}
