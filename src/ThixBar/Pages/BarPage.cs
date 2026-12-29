using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using MatDesktop;
using ThixBar.Bar;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Pages;

/// <summary>
/// "Darstellung": how the bar looks and where it sits – the live preview on a Windows task bar and in a macOS menu bar at the top, below the
/// settings (shown, the place on Windows – right or left in the task bar, floating – and its distance, the menu bar of macOS, chips or plain, text
/// size, spacing, full screen). A change applies at once (like macOS); the business layer checks every value. The widgets keep clear of the
/// buttons of the task bar by themselves; dragging them there with the mouse moves them, too.
/// </summary>
public sealed class BarPage : UserControl, IBarPage
{
    private readonly BarPreview _preview = new(live: true);
    private readonly InfoBar _message = new();
    private readonly ToggleSwitch _show = Switch(T("Widgets anzeigen", "Show widgets"));
    private readonly IReadOnlyList<RadioButton> _placement = Enum.GetValues<BarPlacement>().Select(placement => new RadioButton
    {
        Content = Texts.PlacementName(placement),
        GroupName = "ThixBar.Placement",
        Tag = placement,
        Margin = new Thickness(0, 0, 18, 0),
    }).ToList();
    private readonly Slider _offset = new() { Minimum = 0, Maximum = 1000, TickFrequency = 10, IsSnapToTickEnabled = true, Width = 220 };
    private readonly TextBlock _offsetText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 60 };
    private readonly Button _offsetReset = new() { Content = T("Zurücksetzen", "Reset") };
    private readonly ToggleSwitch _menuBar = Switch(T("Menüleiste von macOS", "Menu bar of macOS"));
    private readonly ComboBox _style = new() { ItemsSource = Enum.GetValues<WidgetStyle>().Select(Texts.StyleName).ToList(), MinWidth = 300 };
    private readonly Slider _fontSize = new() { Minimum = SettingsService.MinFontSize, Maximum = SettingsService.MaxFontSize, TickFrequency = 0.5, IsSnapToTickEnabled = true, Width = 220 };
    private readonly TextBlock _fontSizeText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 50 };
    private readonly Slider _spacing = new() { Minimum = 0, Maximum = 24, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 220 };
    private readonly TextBlock _spacingText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 50 };
    private readonly ToggleSwitch _fullScreen = Switch(T("Im Vollbild ausblenden", "Hide in full screen"));
    private readonly MatSettingRow _placementRow;
    private readonly MatSettingRow _offsetRow;
    private readonly MatSettingRow _menuBarRow;
    private bool _loading;

    public BarPage()
    {
        this.Use(BackgroundProperty, "Mat.Surface");
        AutomationProperties.SetName(_offset, T("Abstand vom Rand", "Distance from the edge"));
        AutomationProperties.SetName(_style, T("Stil", "Style"));
        AutomationProperties.SetName(_fontSize, T("Schriftgröße", "Font size"));
        AutomationProperties.SetName(_spacing, T("Abstand zwischen Widgets", "Space between widgets"));
        _placementRow = Row(
            T("Platz unter Windows", "Place on Windows"),
            T("Die Widgets weichen Start, der Suche und den Programmen in der Taskleiste von selbst aus; reicht der Platz nicht, zeigt „+n“ den Rest. "
            + "Verschieben: die Widgets in der Taskleiste einfach mit der Maus ziehen. Blendet sich die Taskleiste selbst aus, sind sie nur schwebend zu sehen.",
            "The widgets keep clear of Start, the search and the programs in the task bar by themselves; when there is not enough room, “+n” shows the rest. "
            + "To move them, just drag the widgets in the task bar with the mouse. When the task bar hides itself, they show only floating."),
            new WrapPanel { Orientation = Orientation.Horizontal, Children = { _placement[0], _placement[1], _placement[2], _placement[3] } });
        _offsetRow = Row(
            T("Abstand vom Rand", "Distance from the edge"),
            T("Wie weit die Widgets vom Infobereich (rechts) bzw. vom linken Rand wegrücken. Ziehen mit der Maus stellt ihn auch ein.",
                "How far the widgets move away from the notification area (right) or the left edge. Dragging with the mouse sets it too."),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _offset, _offsetText, _offsetReset } });
        _menuBarRow = Row(T("Menüleiste von macOS", "Menu bar of macOS"),
            T("Jedes Widget ein eigener Eintrag in der Menüleiste. Aus: eine schwebende Leiste oben in der Mitte.", "Each widget an item of its own in the menu bar. Off: a floating bar at the top in the middle."),
            _menuBar);
        var fontSize = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _fontSize, _fontSizeText } };
        var fullScreenRow = Row(T("Im Vollbild ausblenden", "Hide in full screen"), T("Bei Spielen, Präsentationen und Videos im Vollbild tritt die Leiste zur Seite.", "With games, presentations and videos in full screen the bar steps aside."), _fullScreen, last: true);
        fullScreenRow.IsVisible = !OperatingSystem.IsLinux(); // BarWindow asks Windows for it, the menu bar of the Mac hides by itself
        var settings = new StackPanel
        {
            Children =
            {
                Row(T("Widgets anzeigen", "Show widgets"), T("Aus: ThixBar bleibt nur im Infobereich – die Werte werden weiter gelesen.", "Off: ThixBar stays in the notification area only – the values are still read."), _show),
                _placementRow,
                _offsetRow,
                _menuBarRow,
                Row(T("Stil", "Style"), T("Kacheln heben jedes Widget leicht ab, schlicht wirkt wie die Symbole des Systems.", "Tiles lift each widget slightly, plain looks like the icons of the system."), _style),
                Row(T("Schriftgröße", "Font size"), null, fontSize),
                Row(T("Abstand zwischen Widgets", "Space between widgets"), null, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _spacing, _spacingText } }),
                fullScreenRow,
            },
        };
        var previewCard = new Border
        {
            Padding = new Thickness(16, 14),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 10, Children = { new IconLabel { Icon = "eye", Text = T("Live-Vorschau", "Live preview") }, _preview } },
        }.Use(Border.BackgroundProperty, "Mat.Surface2").Use(Border.BorderBrushProperty, "Mat.Border");
        var title = new TextBlock { Text = T("Darstellung", "Display") }.Themed("MatText.PageTitle");
        var intro = new TextBlock
        {
            Text = OperatingSystem.IsLinux()
                ? T("Hier schweben deine Widgets oben in der Mitte des Bildschirms. So sehen sie unter Windows und auf dem Mac aus. Ein Klick auf ein Widget öffnet sein Fenster, ein Rechtsklick sein Menü.",
                    "Here your widgets float at the top in the middle of the screen. This is how they look on Windows and on the Mac. A click on a widget opens its window, a right click its menu.")
                : T("So sehen deine Widgets in der Taskleiste von Windows und in der Menüleiste des Mac aus. Ein Klick auf ein Widget öffnet sein Fenster, ein Rechtsklick sein Menü.",
                    "This is how your widgets look in the task bar of Windows and in the menu bar of the Mac. A click on a widget opens its window, a right click its menu."),
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 14),
        }.Themed("MatText.Muted");
        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new StackPanel { Margin = PageLayout.PageMargin, MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left, Spacing = 0, Children = { title, intro, previewCard, _message, settings } },
        };
        _message.Margin = new Thickness(0, 12, 0, 0);

        _show.IsCheckedChanged += (_, _) => Apply(settings => settings with { ShowBar = _show.IsChecked == true });
        foreach (var choice in _placement)
        {
            choice.IsCheckedChanged += (_, _) =>
            {
                if (choice.IsChecked == true && choice.Tag is BarPlacement placement)
                {
                    Apply(settings => settings with { Placement = placement });
                }
            };
        }

        _offset.ValueChanged += (_, _) => Apply(settings => settings with { PlacementOffset = (int)_offset.Value });
        _offsetReset.Click += (_, _) => Apply(settings => settings with { PlacementOffset = 0 });
        _menuBar.IsCheckedChanged += (_, _) => Apply(settings => settings with { UseMenuBar = _menuBar.IsChecked == true });
        _style.SelectionChanged += (_, _) => Apply(settings => settings with { Style = (WidgetStyle)Math.Max(0, _style.SelectedIndex) });
        _fontSize.ValueChanged += (_, _) => Apply(settings => settings with { FontSize = _fontSize.Value });
        _spacing.ValueChanged += (_, _) => Apply(settings => settings with { Spacing = _spacing.Value });
        _fullScreen.IsCheckedChanged += (_, _) => Apply(settings => settings with { HideInFullScreen = _fullScreen.IsChecked == true });
        SettingsService.Changed += (_, _) => Ui.Post(Load);
        Load();
    }

    internal BarPreview Preview => _preview;

    /// <summary>The choices of the place (in the order of <see cref="BarPlacement"/>).</summary>
    public IReadOnlyList<RadioButton> PlacementChoices => _placement;

    public Slider OffsetSlider => _offset;

    public ComboBox StyleBox => _style;

    public Slider FontSizeSlider => _fontSize;

    public void Refresh()
    {
        Load();
        _preview.ShowLive();
    }

    private void Load()
    {
        _loading = true;
        try
        {
            var settings = SettingsService.Get();
            var locked = AccessPolicy.IsConfigurationLocked;
            _show.IsChecked = settings.ShowBar;
            foreach (var choice in _placement)
            {
                choice.IsChecked = choice.Tag is BarPlacement placement && placement == settings.Placement;
            }

            // the scale only grows (a drag in the task bar can go further): never while the slider is held
            _offset.Maximum = Math.Max(_offset.Maximum, settings.PlacementOffset);
            _offset.Value = settings.PlacementOffset;
            _offsetText.Text = $"{settings.PlacementOffset} px";
            _offsetReset.IsVisible = settings.PlacementOffset > 0;
            _menuBar.IsChecked = settings.UseMenuBar;
            _style.SelectedIndex = (int)settings.Style;
            _fontSize.Value = settings.FontSize;
            _fontSizeText.Text = $"{settings.FontSize.ToString("0.#", WidgetFormat.Culture)} pt";
            _spacing.Value = settings.Spacing;
            _spacingText.Text = $"{settings.Spacing:0} px";
            _fullScreen.IsChecked = settings.HideInFullScreen;
            _placementRow.IsVisible = OperatingSystem.IsWindows();
            _offsetRow.IsVisible = OperatingSystem.IsWindows() && settings.Placement != BarPlacement.FloatingTop;
            _menuBarRow.IsVisible = OperatingSystem.IsMacOS();
            foreach (var control in new Control[] { _show, _offset, _offsetReset, _menuBar, _style, _fontSize, _spacing, _fullScreen }.Concat(_placement))
            {
                control.IsEnabled = !locked;
            }

            if (locked)
            {
                _message.Show(T("Die Einstellungen wurden von einem Administrator gesperrt (Richtlinie LockConfiguration).",
                    "The settings were locked by an administrator (policy LockConfiguration)."), InfoSeverity.Warning);
            }
        }
        finally
        {
            _loading = false;
        }
    }

    private void Apply(Func<AppSettings, AppSettings> change)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            SettingsService.Update(change);
            _message.Hide();
        }
        catch (BusinessException exception)
        {
            _message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    private static ToggleSwitch Switch(string name)
    {
        var toggle = new ToggleSwitch { OnContent = "", OffContent = "" };
        AutomationProperties.SetName(toggle, name);
        return toggle;
    }

    private static MatSettingRow Row(string title, string? description, Control control, bool last = false)
    {
        var row = new MatSettingRow { Title = title, Description = description, Content = control };
        if (last)
        {
            row.BorderThickness = new Thickness(0);
        }

        return row;
    }
}
