using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// The menu of a widget (right click in the bar): Details anzeigen, Jetzt aktualisieren, Bearbeiten …, how often it is read (5 s … 5 Min.),
/// Nach links / Nach rechts, Pausieren, Auf diesem Computer ausblenden, ThixBar öffnen. A window of its own (the bar is too small for a menu
/// inside it). Everything it changes goes through the business layer.
/// </summary>
internal sealed class WidgetMenuWindow : BarPopup
{
    private static readonly int[] Intervals = [5, 15, 30, 60, 300];

    private readonly Guid _widgetId;
    private readonly StackPanel _items = new() { Spacing = 2, Margin = new Thickness(6), Width = 300 };

    public WidgetMenuWindow(Guid widgetId, Action showDetails)
    {
        _widgetId = widgetId;
        Title = "Widget-Menü";
        var widget = WidgetService.Get(widgetId);
        var locked = AccessPolicy.IsConfigurationLocked;
        _items.Children.Add(Header(widget?.Name ?? "Widget"));
        _items.Children.Add(Item("eye", "Details anzeigen", () => showDetails()));
        _items.Children.Add(Item("refresh", "Jetzt aktualisieren", () => _ = WidgetEngine.RefreshAsync(widgetId)));
        _items.Children.Add(Item("edit", "Bearbeiten …", () => App.Instance.ShowMainWindow(window => window.ShowWidget(widgetId)), !locked));
        _items.Children.Add(Separator());
        _items.Children.Add(Header("Aktualisieren"));
        var intervals = new WrapPanel { Margin = new Thickness(8, 0, 8, 4) };
        foreach (var seconds in Intervals)
        {
            var chosen = widget?.IntervalSeconds == seconds;
            var button = new Button { Content = seconds < 60 ? $"{seconds} s" : $"{seconds / 60} Min.", Margin = new Thickness(0, 0, 6, 6), IsEnabled = !locked && widget is not null }
                .Themed(chosen ? "MatButton.Primary" : "MatButton");
            button.Click += (_, _) => Do(() => SetInterval(seconds));
            intervals.Children.Add(button);
        }

        _items.Children.Add(intervals);
        _items.Children.Add(Separator());
        _items.Children.Add(Item("chevron-left", "Nach links", () => WidgetService.Move(widgetId, -1), !locked));
        _items.Children.Add(Item("chevron-right", "Nach rechts", () => WidgetService.Move(widgetId, 1), !locked));
        _items.Children.Add(Item("pause", "Pausieren (auf allen Geräten)", () => WidgetService.SetEnabled(widgetId, false), !locked));
        _items.Children.Add(Item("eye-off", "Auf diesem Computer ausblenden", () => WidgetService.SetHiddenHere(widgetId, true)));
        _items.Children.Add(Separator());
        _items.Children.Add(Item("apps", "ThixBar öffnen", () => App.Instance.ShowMainWindow(window => window.ShowWidgets())));
        Body = _items;
    }

    public IReadOnlyList<Button> Items => _items.Children.OfType<Button>().ToList();

    private void SetInterval(int seconds)
    {
        if (WidgetService.Get(_widgetId) is { } widget)
        {
            WidgetService.Update(_widgetId, WidgetService.ToInput(widget) with { IntervalSeconds = seconds });
        }
    }

    private Button Item(string icon, string text, Action action, bool enabled = true)
    {
        var button = new Button
        {
            Content = new IconLabel { Icon = icon, Text = text },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            IsEnabled = enabled,
        }.Themed("MatButton.Ghost");
        button.Click += (_, _) => Do(action);
        return button;
    }

    private void Do(Action action)
    {
        CloseOnce();
        try
        {
            action();
        }
        catch (BusinessException exception)
        {
            App.Instance.Notify("ThixBar", exception.Message, isWarning: true);
        }
    }

    private static TextBlock Header(string text) => new TextBlock
    {
        Text = text,
        FontSize = MatTokens.Type.FsSm,
        FontWeight = FontWeight.SemiBold,
        Margin = new Thickness(10, 6, 10, 4),
        TextTrimming = TextTrimming.CharacterEllipsis,
    }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");

    private static Border Separator() => new Border { Height = 1, Margin = new Thickness(6, 4) }.Use(Border.BackgroundProperty, "Mat.Border");
}
