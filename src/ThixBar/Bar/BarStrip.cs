using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// A row of widget chips – the bar itself (task bar, floating bar) and every preview of it. Live (<see cref="IsLive"/>): it follows the widget
/// engine (new readings, widgets added, moved, removed) and the settings of the bar (style, size, spacing) while it is on the screen. A left click
/// on a chip raises <see cref="ChipClicked"/>, a right click <see cref="ChipMenuRequested"/>.
/// </summary>
internal sealed class BarStrip : StackPanel
{
    private readonly Dictionary<Guid, WidgetChip> _chips = [];
    private bool? _dark;
    private bool _subscribed;
    private int _rebuildPosted;

    public BarStrip()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>Follows the engine while attached (the bar, the previews of the pages); false: shows what <see cref="Show"/> gives.</summary>
    public bool IsLive { get; init; } = true;

    /// <summary>Raised when a chip is clicked with the left button (or Enter / Space).</summary>
    public event EventHandler<WidgetChip>? ChipClicked;

    /// <summary>Raised when a chip is clicked with the right button.</summary>
    public event EventHandler<WidgetChip>? ChipMenuRequested;

    public IReadOnlyList<WidgetChip> Chips => Children.OfType<WidgetChip>().ToList();

    /// <summary>Dark task bar (true), light (false), or by the theme (null).</summary>
    public bool? Dark
    {
        get => _dark;
        set
        {
            _dark = value;
            foreach (var chip in _chips.Values)
            {
                chip.Dark = value;
            }
        }
    }

    /// <summary>Shows the widgets the engine shows now, with their readings.</summary>
    public void Rebuild()
    {
        var settings = SettingsService.Get();
        Show(WidgetEngine.Widgets, WidgetEngine.ReadingOf, WidgetEngine.HistoryOf, settings.Style, settings.FontSize, settings.Spacing);
    }

    /// <summary>Shows widgets with readings and curves from elsewhere (a preview of the form, a picture).</summary>
    public void Show(IReadOnlyList<Widget> widgets, Func<Guid, WidgetReading?> readingOf, Func<Guid, IReadOnlyList<HistoryPoint>> historyOf, WidgetStyle style, double fontSize, double spacing)
    {
        Spacing = spacing;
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
        var chip = new WidgetChip { Focusable = true };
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
