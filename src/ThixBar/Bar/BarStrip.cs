using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// A row of widget chips – the bar itself (task bar, floating bar) and every preview of it. Live (<see cref="IsLive"/>): it follows the widget
/// engine (new readings, widgets added, moved, removed) and the settings of the bar (style, size, spacing) while it is on the screen. A left click
/// on a chip raises <see cref="ChipClicked"/>, a right click <see cref="ChipMenuRequested"/>. Given less room than its widgets need (<see cref="Fit"/>:
/// a small task bar, many programs), it shows the first ones that fit and a chip "+n" for the rest (<see cref="MoreClicked"/>). Side by side every
/// chip has the height of the tallest (two lines, a ring): one row of frames of the same height, the content in their middle.
/// </summary>
internal sealed class BarStrip : StackPanel
{
    private readonly Dictionary<Guid, WidgetChip> _chips = [];
    private readonly MoreChip _more = new() { IsVisible = false, VerticalAlignment = VerticalAlignment.Stretch };
    private bool? _dark;
    private bool _subscribed;
    private int _rebuildPosted;
    private double _limit = double.PositiveInfinity;
    private bool _measured;
    private bool _fitted;
    private double _naturalWidth;
    private double _moreWidth;
    private IReadOnlyList<double> _widths = [];

    public BarStrip()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        _more.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                e.Handled = true;
                MoreClicked?.Invoke(this, _more);
            }
        }, RoutingStrategies.Bubble);
        _more.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                MoreClicked?.Invoke(this, _more);
            }
        };
    }

    /// <summary>Only these widgets (the ones the bar has no room for, in the popup "more"); null: every widget the engine shows.</summary>
    public IReadOnlySet<Guid>? Only { get; init; }

    /// <summary>Raised when the chip "+n" is clicked: the widgets the bar has no room for.</summary>
    public event EventHandler<Control>? MoreClicked;

    /// <summary>The widgets that did not fit (behind "+n").</summary>
    public IReadOnlyList<Widget> Overflow => Children.OfType<WidgetChip>().Where(chip => !chip.IsVisible && chip.Widget is not null).Select(chip => chip.Widget!).ToList();

    /// <summary>The chip "+n" (tests).</summary>
    internal Control More => _more;

    /// <summary>How wide the strip is with every widget (device independent pixels).</summary>
    public double NaturalWidth
    {
        get
        {
            Measure();
            return _naturalWidth;
        }
    }

    /// <summary>How wide the first widget and "+n" are – the room that shows at least one widget.</summary>
    public double FirstWidth
    {
        get
        {
            Measure();
            return _widths.Count > 0 ? _widths[0] + Spacing + _moreWidth : _moreWidth;
        }
    }

    /// <summary>How wide the chip "+n" is – the least room the strip needs.</summary>
    public double MoreWidth
    {
        get
        {
            Measure();
            return _moreWidth;
        }
    }

    /// <summary>Follows the engine while attached (the bar, the previews of the pages); false: shows what <see cref="Show"/> gives.</summary>
    public bool IsLive { get; init; } = true;

    /// <summary>Raised when a chip is clicked with the left button (or Enter / Space).</summary>
    public event EventHandler<WidgetChip>? ChipClicked;

    /// <summary>Raised when a chip is clicked with the right button.</summary>
    public event EventHandler<WidgetChip>? ChipMenuRequested;

    public IReadOnlyList<WidgetChip> Chips => Children.OfType<WidgetChip>().ToList();

    /// <summary>Gives the strip at most <paramref name="width"/> (device independent pixels; infinity: as wide as it wants).</summary>
    public void Fit(double width)
    {
        if (_fitted && _measured && Math.Abs(width - _limit) < 0.5)
        {
            return;
        }

        _limit = width;
        ApplyFit();
    }

    /// <summary>Dark task bar (true), light (false), or by the theme (null).</summary>
    public bool? Dark
    {
        get => _dark;
        set
        {
            if (_dark == value)
            {
                return;
            }

            _dark = value;
            foreach (var chip in _chips.Values)
            {
                chip.Dark = value;
            }

            _more.Dark = value;
        }
    }

    /// <summary>Shows the widgets the engine shows now, with their readings.</summary>
    public void Rebuild()
    {
        var settings = SettingsService.Get();
        var widgets = Only is { } only ? WidgetEngine.Widgets.Where(widget => only.Contains(widget.Id)).ToList() : WidgetEngine.Widgets;
        Show(widgets, WidgetEngine.ReadingOf, WidgetEngine.HistoryOf, settings.Style, settings.FontSize, settings.Spacing);
    }

    /// <summary>Shows widgets with readings and curves from elsewhere (a preview of the form, a picture).</summary>
    public void Show(IReadOnlyList<Widget> widgets, Func<Guid, WidgetReading?> readingOf, Func<Guid, IReadOnlyList<HistoryPoint>> historyOf, WidgetStyle style, double fontSize, double spacing)
    {
        Spacing = spacing;
        _measured = false;
        var keep = widgets.Select(widget => widget.Id).ToHashSet();
        foreach (var id in _chips.Keys.Where(id => !keep.Contains(id)).ToList())
        {
            _chips.Remove(id);
        }

        Children.Clear();
        foreach (var widget in widgets)
        {
            if (!_chips.TryGetValue(widget.Id, out var chip))
            {
                chip = NewChip();
                _chips[widget.Id] = chip;
            }

            chip.Dark = _dark;
            chip.Show(widget, readingOf(widget.Id), historyOf(widget.Id), style, fontSize);
            Children.Add(chip);
        }

        _more.Show(style, fontSize, _dark);
        Children.Add(_more);
        ApplyFit();
    }

    /// <summary>The width of every chip and of "+n" (measured with every chip shown; again only after a change).</summary>
    private void Measure()
    {
        if (_measured)
        {
            return;
        }

        // a hidden control measures nothing: each is shown for its measure and hidden again as it was
        var chips = Children.OfType<WidgetChip>().ToList();
        var widths = new List<double>(chips.Count);
        foreach (var chip in chips)
        {
            var visible = chip.IsVisible;
            chip.IsVisible = true;
            chip.Measure(Size.Infinity);
            widths.Add(chip.DesiredSize.Width);
            chip.IsVisible = visible;
        }

        _widths = widths;
        _naturalWidth = widths.Sum() + Spacing * Math.Max(0, widths.Count - 1);
        var (count, moreVisible) = (_more.Count, _more.IsVisible);
        _more.Count = Math.Max(9, chips.Count);
        _more.IsVisible = true;
        _more.Measure(Size.Infinity);
        _moreWidth = _more.DesiredSize.Width;
        (_more.Count, _more.IsVisible) = (count, moreVisible);
        _measured = true;
        _fitted = false;
    }

    /// <summary>Shows the first widgets that fit in the room given and "+n" for the rest – or every widget.</summary>
    private void ApplyFit()
    {
        Measure();
        var chips = Children.OfType<WidgetChip>().ToList();
        var shown = chips.Count;
        if (_naturalWidth > _limit + 0.5)
        {
            var used = _moreWidth;
            shown = 0;
            while (shown < chips.Count && used + Spacing + _widths[shown] <= _limit + 0.5)
            {
                used += Spacing + _widths[shown];
                shown++;
            }
        }

        for (var index = 0; index < chips.Count; index++)
        {
            chips[index].IsVisible = index < shown;
        }

        _more.Count = chips.Count - shown;
        _more.IsVisible = shown < chips.Count;
        _fitted = true;
        ToolTip.SetTip(_more, _more.IsVisible ? F("Weitere Widgets: {0}", "More widgets: {0}", string.Join(", ", chips.Skip(shown).Select(chip => chip.Widget?.Name))) : null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!IsLive || _subscribed)
        {
            return;
        }

        _subscribed = true;
        WidgetEngine.ReadingChanged += OnReading;
        WidgetEngine.WidgetsChanged += OnWidgets;
        SettingsService.Changed += OnSettings;
        Rebuild();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (!_subscribed)
        {
            return;
        }

        _subscribed = false;
        WidgetEngine.ReadingChanged -= OnReading;
        WidgetEngine.WidgetsChanged -= OnWidgets;
        SettingsService.Changed -= OnSettings;
    }

    private WidgetChip NewChip()
    {
        var chip = new WidgetChip { Focusable = true, VerticalAlignment = VerticalAlignment.Stretch };
        chip.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Right)
            {
                e.Handled = true;
                ChipMenuRequested?.Invoke(this, chip);
            }
            else if (e.InitialPressMouseButton == MouseButton.Left)
            {
                e.Handled = true;
                ChipClicked?.Invoke(this, chip);
            }
        }, RoutingStrategies.Bubble);
        chip.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                ChipClicked?.Invoke(this, chip);
            }
        };
        return chip;
    }

    private void OnReading(object? sender, ReadingChange change) => Ui.Post(() =>
    {
        if (_chips.TryGetValue(change.Widget.Id, out var chip) && chip.Widget is { } widget)
        {
            var settings = SettingsService.Get();
            chip.Show(widget, change.Reading, WidgetEngine.HistoryOf(widget.Id), settings.Style, settings.FontSize);
            _measured = false;
            if (!double.IsPositiveInfinity(_limit))
            {
                ApplyFit();
            }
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
            if (_subscribed)
            {
                Rebuild();
            }
        });
    }
}

/// <summary>The chip "+n" of a bar with less room than widgets: as a widget chip looks, the number of widgets behind it.</summary>
internal sealed class MoreChip : Border
{
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly MatIcon _icon = new() { Icon = "chevron-up", Size = 14, VerticalAlignment = VerticalAlignment.Center };
    private WidgetStyle _style = WidgetStyle.Chip;
    private double _fontSize = 12;
    private bool? _dark;
    private bool _isHovered;
    private int _count;

    public MoreChip()
    {
        Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { _icon, _text } };
        VerticalAlignment = VerticalAlignment.Center;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        Avalonia.Automation.AutomationProperties.SetName(this, T("Weitere Widgets", "More widgets"));
        PointerEntered += (_, _) =>
        {
            _isHovered = true;
            Apply();
        };
        PointerExited += (_, _) =>
        {
            _isHovered = false;
            Apply();
        };
        ActualThemeVariantChanged += (_, _) => Apply();
    }

    /// <summary>How many widgets are behind it.</summary>
    public int Count
    {
        get => _count;
        set
        {
            _count = value;
            _text.Text = $"+{value}";
        }
    }

    public bool? Dark
    {
        get => _dark;
        set
        {
            _dark = value;
            Apply();
        }
    }

    public void Show(WidgetStyle style, double fontSize, bool? dark)
    {
        _style = style;
        _fontSize = fontSize;
        _dark = dark;
        Apply();
    }

    private void Apply()
    {
        var dark = _dark ?? WidgetPalette.IsDark(this);
        _text.FontSize = _fontSize;
        _text.Foreground = WidgetPalette.Brush(WidgetColor.Default, dark);
        _icon.Size = Math.Round(_fontSize * 1.1);
        _icon.Foreground = WidgetPalette.Brush(WidgetColor.Muted, dark);
        if (_style == WidgetStyle.Chip)
        {
            Background = WidgetPalette.ChipBackground(dark, _isHovered);
            BorderBrush = WidgetPalette.ChipBorder(dark);
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(7);
            Padding = new Thickness(7, 3, 9, 3);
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
