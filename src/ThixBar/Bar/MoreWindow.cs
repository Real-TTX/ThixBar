using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using ThixBar.Controls;

namespace ThixBar.Bar;

/// <summary>
/// The widgets the task bar has no room for (behind the chip "+n"): one below the other, live, each with its click and its menu like in the bar.
/// </summary>
internal sealed class MoreWindow : BarPopup
{
    private readonly BarStrip _strip;

    public MoreWindow(IReadOnlyCollection<Guid> widgets)
    {
        Title = "ThixBar – Weitere Widgets";
        _strip = new BarStrip { Only = widgets.ToHashSet(), Spacing = 4 };
        _strip.Orientation = Orientation.Vertical;
        _strip.HorizontalAlignment = HorizontalAlignment.Stretch;
        _strip.ChipClicked += (_, chip) => ChipClicked?.Invoke(this, chip);
        _strip.ChipMenuRequested += (_, chip) => ChipMenuRequested?.Invoke(this, chip);
        Body = new StackPanel
        {
            Margin = new Thickness(12, 10, 12, 12),
            Spacing = 8,
            MinWidth = 180,
            Children = { new IconLabel { Icon = "chevron-up", Text = "Weitere Widgets" }, _strip },
        };
    }

    public event EventHandler<WidgetChip>? ChipClicked;

    public event EventHandler<WidgetChip>? ChipMenuRequested;

    public BarStrip Strip => _strip;
}
