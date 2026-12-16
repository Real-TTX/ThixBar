using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// The clock of the moving dots: about 25 frames a second for the window, half of that for the bar (it is always on the screen), only while a
/// flow is on the screen.
/// </summary>
internal static class FlowClock
{
    private static readonly Stopwatch Watch = Stopwatch.StartNew();
    private static readonly Dictionary<Control, bool> Drawing = [];
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(1);
    private static DispatcherTimer? _timer;
    private static long _ticks;

    /// <summary>Snapshots: the dots stand still at this moment (the pictures stay alike).</summary>
    internal static double? PinnedSeconds { get; set; }

    public static double Seconds => PinnedSeconds ?? Watch.Elapsed.TotalSeconds;

    /// <summary>Draws <paramref name="control"/> again with every frame – or every second one when <paramref name="slow"/>.</summary>
    public static void Attach(Control control, bool slow = false)
    {
        Drawing[control] = slow;
        if (_timer is null)
        {
            _timer = new DispatcherTimer { Interval = Frame };
            _timer.Tick += (_, _) =>
            {
                _ticks++;
                var moving = false;
                foreach (var (drawn, isSlow) in Drawing.ToList())
                {
                    // only what is on the screen and has something flowing (a chip behind "+n", a hidden bar, a flow of zero: nothing to draw)
                    if (!drawn.IsEffectivelyVisible || TopLevel.GetTopLevel(drawn) is not { IsVisible: true } || drawn is IFlowing { IsFlowing: false })
                    {
                        continue;
                    }

                    moving = true;
                    if (!isSlow || _ticks % 2 == 0)
                    {
                        drawn.InvalidateVisual();
                    }
                }

                // nothing moves: look again once a second instead of 25 times
                _timer.Interval = moving ? Frame : Idle;
            };
        }

        _timer.Start();
    }

    public static void Detach(Control control)
    {
        Drawing.Remove(control);
        if (Drawing.Count == 0)
        {
            _timer?.Stop();
        }
    }

    /// <summary>A control with dots that run while something flows.</summary>
    public interface IFlowing
    {
        bool IsFlowing { get; }
    }

    /// <summary>How fast the dots of a flow run (rounds a second): slow for a little, fast for most of what flows – like Home Assistant (1–6 s a round).</summary>
    public static double Speed(double flow, double total) => total <= 0 ? 0 : 1 / (6 - Math.Clamp(flow / total, 0, 1) * 5);
}

/// <summary>A short line with dots running along it in the colour of what flows – the flows between the nodes of the bar's energy widget.</summary>
internal sealed class FlowDots : Control, FlowClock.IFlowing
{
    private double _speed;
    private int _direction;
    private Color _color;

    static FlowDots()
    {
        AffectsRender<FlowDots>(BoundsProperty);
    }

    /// <summary>The direction the dots run (1 right, −1 left, 0 nothing flows).</summary>
    public int Direction => _direction;

    public bool IsFlowing => _direction != 0;

    public void Show(int direction, double speed, Color color)
    {
        _direction = direction;
        _speed = speed;
        _color = color;
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FlowClock.Attach(this, slow: true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        FlowClock.Detach(this);
    }

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width < 6 || Bounds.Height < 1)
        {
            return; // not laid out yet (or squeezed to nothing)
        }

        var y = Bounds.Height / 2;
        var line = new Color((byte)(_direction == 0 ? 50 : 90), _color.R, _color.G, _color.B);
        context.DrawLine(new Pen(new SolidColorBrush(line), 1.2), new Point(1, y), new Point(Bounds.Width - 1, y));
        if (_direction == 0)
        {
            return;
        }

        var brush = new SolidColorBrush(_color);
        var phase = FlowClock.Seconds * Math.Max(0.35, _speed * 1.6) % 1;
        for (var dot = 0; dot < 2; dot++)
        {
            var place = (phase + dot / 2.0) % 1;
            var x = _direction > 0 ? place * Bounds.Width : (1 - place) * Bounds.Width;
            context.DrawEllipse(brush, null, new Point(Math.Clamp(x, 2, Bounds.Width - 2), y), 1.8, 1.8);
        }
    }
}

/// <summary>
/// The energy of a home like the energy dashboard of Home Assistant shows it – in the window of an energy widget: the sun on top, the grid on the
/// left, the home on the right, the battery below, lines between them with dots running in the colour of what flows (faster for more), the ring of
/// the home in the shares of where its energy comes from, "Jetzt" (kW) or "Heute" (kWh), self-sufficiency, gas, water and the devices.
/// </summary>
internal sealed class EnergyFlowView : StackPanel
{
    private const double DiagramWidth = 404;
    private const double DiagramHeight = 300;
    private const double Radius = 36;
    private static readonly Point SolarAt = new(DiagramWidth / 2, 44);
    private static readonly Point GridAt = new(54, 150);
    private static readonly Point HomeAt = new(DiagramWidth - 54, 150);
    private static readonly Point BatteryAt = new(DiagramWidth / 2, 256);

    private readonly ToggleButton _now = new() { Content = T("Jetzt", "Now"), Padding = new Thickness(14, 4) };
    private readonly ToggleButton _today = new() { Content = T("Heute", "Today"), Padding = new Thickness(14, 4) };
    private readonly TextBlock _summary = new() { FontSize = MatTokens.Type.FsSm, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly FlowLines _lines = new() { Width = DiagramWidth, Height = DiagramHeight };
    private readonly Canvas _nodes = new() { Width = DiagramWidth, Height = DiagramHeight };
    private readonly StackPanel _devices = new() { Spacing = 6 };
    private readonly TextBlock _extras = new() { FontSize = MatTokens.Type.FsSm, TextWrapping = TextWrapping.Wrap };
    private EnergyFlow? _flow;
    private bool _showToday;
    private bool? _chosenToday;

    public EnergyFlowView()
    {
        Spacing = 10;
        _summary.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        _extras.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        AutomationProperties.SetName(_now, T("Leistung jetzt", "Power now"));
        AutomationProperties.SetName(_today, T("Energie heute", "Energy today"));
        _now.Click += (_, _) => Choose(today: false);
        _today.Click += (_, _) => Choose(today: true);
        var switcher = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _now, _today } };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        head.Children.Add(switcher);
        Grid.SetColumn(_summary, 1);
        head.Children.Add(_summary);
        Children.Add(head);
        Children.Add(new Panel { Width = DiagramWidth, Height = DiagramHeight, HorizontalAlignment = HorizontalAlignment.Center, Children = { _lines, _nodes } });
        Children.Add(_extras);
        Children.Add(_devices);
    }

    /// <summary>Shows today (kWh) instead of now (kW).</summary>
    public bool ShowsToday => _showToday;

    /// <summary>The lines with their flows (tests).</summary>
    internal FlowLines Lines => _lines;

    /// <summary>The words of the nodes ("Solar 3,41 kW", tests and screen readers).</summary>
    public IReadOnlyList<string> NodeTexts => _nodes.Children.OfType<Control>().Select(AutomationProperties.GetName).OfType<string>().Where(name => name.Length > 0).ToList();

    public IReadOnlyList<string> DeviceTexts => _devices.Children.OfType<Control>().Select(AutomationProperties.GetName).OfType<string>().Where(name => name.Length > 0).ToList();

    public void Choose(bool today)
    {
        _chosenToday = today;
        Draw();
    }

    public void Show(EnergyFlow flow)
    {
        _flow = flow;
        Draw();
    }

    private void Draw()
    {
        if (_flow is not { } flow)
        {
            return;
        }

        // the choice of the person while its figures exist, else what there is (a reading without "now" does not undo the choice)
        _showToday = _chosenToday == true ? flow.HasToday || !flow.HasLive : !flow.HasLive;
        var dark = WidgetPalette.IsDark(this);
        _now.IsChecked = !_showToday;
        _today.IsChecked = _showToday;
        _now.IsEnabled = flow.HasLive;
        _today.IsEnabled = flow.HasToday;
        var figures = _showToday ? flow.Today : flow.Now;
        var unit = _showToday ? "kWh" : "kW";
        _summary.Text = EnergyDashboard.SelfSufficiency(figures) is { } share && flow.HasGrid ? F("Autarkie {0} %", "Self-sufficiency {0} %", WidgetFormat.Number(share * 100, 0)) : "";
        _lines.Show(flow, figures, dark);

        _nodes.Children.Clear();
        if (flow.HasSolar)
        {
            AddNode(SolarAt, "sun", WidgetColor.Amber, "Solar", [(Amount(figures.Solar, unit), WidgetColor.Default)], dark);
        }

        if (flow.HasGrid)
        {
            AddNode(GridAt, "plug", WidgetColor.Blue, T("Netz", "Grid"),
                [("→ " + Amount(figures.GridImport, unit), WidgetColor.Blue), ("← " + Amount(figures.GridExport, unit), WidgetColor.Violet)], dark);
        }

        if (flow.HasBattery)
        {
            var lines = new List<(string, WidgetColor)>();
            if (flow.BatteryLevel is { } level)
            {
                lines.Add(($"{WidgetFormat.Number(level, 0)} %", WidgetColor.Default));
            }

            lines.Add(("↓ " + Amount(figures.BatteryIn, unit), WidgetColor.Pink));
            lines.Add(("↑ " + Amount(figures.BatteryOut, unit), WidgetColor.Teal));
            AddNode(BatteryAt, figures.BatteryIn > figures.BatteryOut ? "battery-charging" : "battery", WidgetColor.Teal, T("Akku", "Battery"), lines, dark);
        }

        AddNode(HomeAt, "home", WidgetColor.Accent, T("Haus", "Home"), [(Amount(figures.Home, unit), WidgetColor.Default)], dark, ring: true);

        var extras = new List<string>();
        if (flow.GasToday is { } gas)
        {
            extras.Add(F("Gas heute {0} {1}", "Gas today {0} {1}", WidgetFormat.Number(gas, 2), flow.GasUnit).Trim());
        }

        if (flow.WaterToday is { } water)
        {
            extras.Add(F("Wasser heute {0} {1}", "Water today {0} {1}", WidgetFormat.Number(water, 2), flow.WaterUnit).Trim());
        }

        if (!flow.HasLive)
        {
            extras.Add(T("Für „Jetzt“ trage im Energie-Dashboard von Home Assistant Leistungssensoren ein (ab 2025.12).",
                "For “Now”, add power sensors to the energy dashboard of Home Assistant (2025.12 or later)."));
        }

        _extras.Text = string.Join(" · ", extras);
        _extras.IsVisible = extras.Count > 0;
        ShowDevices(flow, dark);
    }

    private static Color Faint(Color color, byte alpha) => new(alpha, color.R, color.G, color.B);

    private static string Amount(double value, string unit) => $"{WidgetFormat.Number(value, Math.Abs(value) < 10 ? 2 : 1)} {unit}";

    /// <summary>A node: a circle in its colour (the home's ring is drawn by the lines), its icon and numbers, its name below.</summary>
    private void AddNode(Point center, string icon, WidgetColor color, string name, IReadOnlyList<(string Text, WidgetColor Color)> lines, bool dark, bool ring = false)
    {
        var content = new StackPanel { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new MatIcon { Icon = icon, Size = lines.Count > 2 ? 16 : 20, Foreground = WidgetPalette.Brush(color, dark), HorizontalAlignment = HorizontalAlignment.Center });
        foreach (var (text, tint) in lines)
        {
            content.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = lines.Count > 1 ? 10.5 : 12,
                FontWeight = lines.Count > 1 ? FontWeight.Normal : FontWeight.SemiBold,
                Foreground = WidgetPalette.Brush(tint, dark),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }

        // the home's disc sits inside its ring (the lines draw the ring in the shares of its sources)
        var size = ring ? Radius - 3 : Radius;
        var circle = new Border
        {
            Width = size * 2,
            Height = size * 2,
            CornerRadius = new CornerRadius(size),
            BorderThickness = new Thickness(ring ? 0 : 2),
            BorderBrush = WidgetPalette.Brush(color, dark),
            Child = content,
        }.Use(Border.BackgroundProperty, "Mat.Surface");
        AutomationProperties.SetName(circle, $"{name} {string.Join(" ", lines.Select(line => line.Text))}");
        Canvas.SetLeft(circle, center.X - size);
        Canvas.SetTop(circle, center.Y - size);
        _nodes.Children.Add(circle);

        var label = new TextBlock { Text = name, FontSize = MatTokens.Type.FsSm, Width = 90, TextAlignment = TextAlignment.Center }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        Canvas.SetLeft(label, center.X - 45);
        Canvas.SetTop(label, center == SolarAt ? center.Y - Radius - 18 : center.Y + Radius + 2);
        _nodes.Children.Add(label);
    }

    /// <summary>The devices using most: their name, a bar of their share and their power now (or energy today).</summary>
    private void ShowDevices(EnergyFlow flow, bool dark)
    {
        _devices.Children.Clear();
        var shown = flow.Devices
            .Select(device => (device.Name, Amount: _showToday ? device.Today : device.Power))
            .Where(device => device.Amount is > 0.0005)
            .OrderByDescending(device => device.Amount)
            .Take(8)
            .ToList();
        if (shown.Count == 0)
        {
            return;
        }

        var top = shown.Max(device => device.Amount!.Value);
        var unit = _showToday ? "kWh" : "kW";
        _devices.Children.Add(new TextBlock { Text = T("Geräte", "Devices"), FontSize = MatTokens.Type.FsSm, FontWeight = FontWeight.SemiBold });
        foreach (var (name, amount) in shown)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("140,*,Auto"), ColumnSpacing = 10 };
            row.Children.Add(new TextBlock { Text = name, FontSize = MatTokens.Type.FsSm, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var bar = new ValueBars { VerticalAlignment = VerticalAlignment.Center };
            bar.Show([(amount!.Value / top, WidgetPalette.ColorOf(WidgetColor.Accent, dark))], Faint(WidgetPalette.ColorOf(WidgetColor.Muted, dark), 50), 5);
            Grid.SetColumn(bar, 1);
            row.Children.Add(bar);
            var text = new TextBlock { Text = Amount(amount.Value, unit), FontSize = MatTokens.Type.FsSm, MinWidth = 64, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 2);
            row.Children.Add(text);
            AutomationProperties.SetName(row, $"{name} {text.Text}");
            _devices.Children.Add(row);
        }
    }

    /// <summary>The lines between the nodes, the dots running along them, and the ring of the home in the shares of its sources.</summary>
    internal sealed class FlowLines : Control, FlowClock.IFlowing
    {
        private readonly List<(Point[] Curve, double Flow, Color Color, bool Shown)> _paths = [];
        private readonly List<(double Share, Color Color)> _ring = [];
        private Color _homeColor;
        private double _total;

        public IReadOnlyList<double> Flows => _paths.Where(path => path.Shown).Select(path => path.Flow).ToList();

        public bool IsFlowing => _paths.Any(path => path.Shown && path.Flow > 0.0005);

        public void Show(EnergyFlow flow, EnergyFigures figures, bool dark)
        {
            Color Of(WidgetColor color) => WidgetPalette.ColorOf(color, dark);
            _paths.Clear();
            _ring.Clear();
            _homeColor = Of(WidgetColor.Accent);
            var solar = flow.HasSolar;
            var grid = flow.HasGrid;
            var battery = flow.HasBattery;
            // each a cubic curve (start, two handles, end), drawn in the direction energy flows
            Add([new(GridAt.X + Radius, GridAt.Y), new(150, GridAt.Y), new(250, HomeAt.Y), new(HomeAt.X - Radius, HomeAt.Y)], figures.GridToHome, Of(WidgetColor.Blue), grid);
            Add([new(SolarAt.X + 6, SolarAt.Y + Radius), new(SolarAt.X + 6, 130), new(250, HomeAt.Y - 6), new(HomeAt.X - Radius + 2, HomeAt.Y - 10)], figures.SolarToHome, Of(WidgetColor.Amber), solar);
            Add([new(SolarAt.X - 6, SolarAt.Y + Radius), new(SolarAt.X - 6, 130), new(150, GridAt.Y - 6), new(GridAt.X + Radius - 2, GridAt.Y - 10)], figures.SolarToGrid, Of(WidgetColor.Violet), solar && grid);
            Add([new(SolarAt.X, SolarAt.Y + Radius), new(SolarAt.X, 120), new(BatteryAt.X, 180), new(BatteryAt.X, BatteryAt.Y - Radius)], figures.SolarToBattery, Of(WidgetColor.Pink), solar && battery);
            Add([new(BatteryAt.X + 6, BatteryAt.Y - Radius), new(BatteryAt.X + 6, 170), new(250, HomeAt.Y + 6), new(HomeAt.X - Radius + 2, HomeAt.Y + 10)], figures.BatteryToHome, Of(WidgetColor.Teal), battery);
            Add([new(BatteryAt.X - 6, BatteryAt.Y - Radius), new(BatteryAt.X - 6, 170), new(150, GridAt.Y + 6), new(GridAt.X + Radius - 2, GridAt.Y + 10)], figures.BatteryToGrid, Of(WidgetColor.Violet), battery && grid);
            Add([new(GridAt.X + Radius - 2, GridAt.Y + 10), new(150, GridAt.Y + 6), new(BatteryAt.X - 6, 170), new(BatteryAt.X - 6, BatteryAt.Y - Radius)], figures.GridToBattery, Of(WidgetColor.Blue), battery && grid);
            _total = _paths.Where(path => path.Shown).Sum(path => path.Flow);
            var home = Math.Max(figures.Home, figures.SolarToHome + figures.BatteryToHome + figures.GridToHome);
            if (home > 0.0005)
            {
                _ring.Add((figures.SolarToHome / home, Of(WidgetColor.Amber)));
                _ring.Add((figures.BatteryToHome / home, Of(WidgetColor.Teal)));
                _ring.Add((figures.GridToHome / home, Of(WidgetColor.Blue)));
            }

            InvalidateVisual();
        }

        private void Add(Point[] curve, double flow, Color color, bool shown)
        {
            // the grid to the battery shares the line of the battery to the grid: drawn once, its dots run the other way
            if (shown && _paths.Any(path => path.Shown && SameLine(path.Curve, curve)))
            {
                shown = flow > 0.0005;
            }

            _paths.Add((curve, Math.Max(0, flow), color, shown));
        }

        private static bool SameLine(Point[] a, Point[] b) => a[0] == b[3] && a[3] == b[0];

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            FlowClock.Attach(this);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            FlowClock.Detach(this);
        }

        public override void Render(DrawingContext context)
        {
            var seconds = FlowClock.Seconds;
            foreach (var (curve, _, color, shown) in _paths.Where(path => path.Shown))
            {
                var geometry = new StreamGeometry();
                using (var stream = geometry.Open())
                {
                    stream.BeginFigure(curve[0], false);
                    stream.CubicBezierTo(curve[1], curve[2], curve[3]);
                    stream.EndFigure(false);
                }

                context.DrawGeometry(null, new Pen(new SolidColorBrush(color, 0.35), 1.5), geometry);
            }

            foreach (var (curve, flow, color, _) in _paths.Where(path => path.Shown && path.Flow > 0.0005))
            {
                var speed = FlowClock.Speed(flow, _total);
                var brush = new SolidColorBrush(color);
                var dots = flow / Math.Max(_total, 1e-9) > 0.4 ? 3 : flow / Math.Max(_total, 1e-9) > 0.12 ? 2 : 1;
                for (var dot = 0; dot < dots; dot++)
                {
                    var t = (seconds * speed + (double)dot / dots) % 1;
                    context.DrawEllipse(brush, null, PointOn(curve, t), 3, 3);
                }
            }

            // the ring of the home: where its energy comes from (sun, battery, grid), else a plain ring
            var center = HomeAt;
            var radius = Radius - 1.5;
            var start = -Math.PI / 2;
            if (_ring.Sum(part => part.Share) < 0.001)
            {
                context.DrawEllipse(null, new Pen(new SolidColorBrush(_homeColor), 3), center, radius, radius);
                return;
            }

            foreach (var (share, color) in _ring.Where(part => part.Share > 0.002))
            {
                var sweep = Math.Min(share, 1) * 2 * Math.PI;
                if (sweep >= 2 * Math.PI - 0.01)
                {
                    context.DrawEllipse(null, new Pen(new SolidColorBrush(color), 3), center, radius, radius);
                    break;
                }

                var arc = new StreamGeometry();
                using (var stream = arc.Open())
                {
                    stream.BeginFigure(new Point(center.X + radius * Math.Cos(start), center.Y + radius * Math.Sin(start)), false);
                    var end = start + sweep;
                    stream.ArcTo(new Point(center.X + radius * Math.Cos(end), center.Y + radius * Math.Sin(end)), new Size(radius, radius), 0, sweep > Math.PI, SweepDirection.Clockwise);
                    stream.EndFigure(false);
                }

                context.DrawGeometry(null, new Pen(new SolidColorBrush(color), 3), arc);
                start += sweep;
            }
        }

        private static Point PointOn(Point[] curve, double t)
        {
            var u = 1 - t;
            return new Point(
                u * u * u * curve[0].X + 3 * u * u * t * curve[1].X + 3 * u * t * t * curve[2].X + t * t * t * curve[3].X,
                u * u * u * curve[0].Y + 3 * u * u * t * curve[1].Y + 3 * u * t * t * curve[2].Y + t * t * t * curve[3].Y);
        }
    }
}
