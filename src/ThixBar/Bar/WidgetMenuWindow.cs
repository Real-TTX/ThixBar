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
        Title = T("Widget-Menü", "Widget menu");
        var widget = WidgetService.Get(widgetId);
        var locked = AccessPolicy.IsConfigurationLocked;
        _items.Children.Add(Header(widget?.Name ?? "Widget"));
        _items.Children.Add(Item("eye", T("Details anzeigen", "Show details"), () => showDetails()));
        _items.Children.Add(Item("refresh", T("Jetzt aktualisieren", "Refresh now"), () => _ = WidgetEngine.RefreshAsync(widgetId)));
        _items.Children.Add(Item("edit", T("Bearbeiten …", "Edit …"), () => App.Instance.ShowMainWindow(window => window.ShowWidget(widgetId)), !locked));
        _items.Children.Add(Separator());
        _items.Children.Add(Header(T("Aktualisieren", "Refresh")));
        var intervals = new WrapPanel { Margin = new Thickness(8, 0, 8, 4) };
        foreach (var seconds in Intervals)
        {
            var chosen = widget?.IntervalSeconds == seconds;
            var button = new Button { Content = seconds < 60 ? $"{seconds} s" : F("{0} Min.", "{0} min", seconds / 60), Margin = new Thickness(0, 0, 6, 6), IsEnabled = !locked && widget is not null }
                .Themed(chosen ? "MatButton.Primary" : "MatButton");
            button.Click += (_, _) => Do(() => SetInterval(seconds));
            intervals.Children.Add(button);
        }

        _items.Children.Add(intervals);
        _items.Children.Add(Separator());
        _items.Children.Add(Item("chevron-left", T("Nach links", "Move left"), () => WidgetService.Move(widgetId, -1), !locked));
        _items.Children.Add(Item("chevron-right", T("Nach rechts", "Move right"), () => WidgetService.Move(widgetId, 1), !locked));
        _items.Children.Add(Item("pause", T("Pausieren (auf allen Geräten)", "Pause (on every device)"), () => WidgetService.SetEnabled(widgetId, false), !locked));
        _items.Children.Add(Item("eye-off", T("Auf diesem Computer ausblenden", "Hide on this computer"), () => WidgetService.SetHiddenHere(widgetId, true)));
        _items.Children.Add(Separator());
        _items.Children.Add(Item("apps", T("ThixBar öffnen", "Open ThixBar"), () => App.Instance.ShowMainWindow(window => window.ShowWidgets())));
        Body = _items;
    }

    public IReadOnlyList<Button> Items => _items.Children.OfType<Button>().ToList();

    private void SetInterval(int seconds)
    {
        WidgetService.SetInterval(_widgetId, seconds);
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
