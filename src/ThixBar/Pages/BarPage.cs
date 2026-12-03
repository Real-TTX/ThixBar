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
/// settings (shown, place on Windows with its distance, the menu bar of macOS, chips or plain, text size, spacing, full screen). A change applies
/// at once (like macOS); the business layer checks every value.
/// </summary>
public sealed class BarPage : UserControl, IBarPage
{
    private readonly BarPreview _preview = new(live: true);
    private readonly InfoBar _message = new();
    private readonly ToggleSwitch _show = Switch("Widgets anzeigen");
    private readonly ComboBox _placement = new() { ItemsSource = Enum.GetValues<BarPlacement>().Select(Texts.PlacementName).ToList(), MinWidth = 360 };
    private readonly NumericUpDown _offset = new() { Minimum = 0, Maximum = SettingsService.MaxPlacementOffset, Increment = 10, FormatString = "0", MinWidth = 140 };
    private readonly ToggleSwitch _menuBar = Switch("Menüleiste von macOS");
    private readonly ComboBox _style = new() { ItemsSource = Enum.GetValues<WidgetStyle>().Select(Texts.StyleName).ToList(), MinWidth = 300 };
    private readonly Slider _fontSize = new() { Minimum = SettingsService.MinFontSize, Maximum = SettingsService.MaxFontSize, TickFrequency = 0.5, IsSnapToTickEnabled = true, Width = 220 };
    private readonly TextBlock _fontSizeText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 50 };
    private readonly Slider _spacing = new() { Minimum = 0, Maximum = 24, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 220 };
    private readonly TextBlock _spacingText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 50 };
    private readonly ToggleSwitch _fullScreen = Switch("Im Vollbild ausblenden");
    private readonly MatSettingRow _placementRow;
    private readonly MatSettingRow _offsetRow;
    private readonly MatSettingRow _menuBarRow;
    private bool _loading;

    public BarPage()
    {
        this.Use(BackgroundProperty, "Mat.Surface");
        AutomationProperties.SetName(_placement, "Platz der Leiste");
        AutomationProperties.SetName(_style, "Stil");
        AutomationProperties.SetName(_fontSize, "Schriftgröße");
        AutomationProperties.SetName(_spacing, "Abstand zwischen Widgets");
        _placementRow = Row("Platz unter Windows", "Wo die Widgets sitzen. Blendet sich die Taskleiste selbst aus, sind sie nur schwebend zu sehen.", _placement);
        _offsetRow = Row("Abstand (Pixel)", "Rückt die Leiste vom Infobereich bzw. vom Rand weg – zum Beispiel neben das Wetter-Widget von Windows.", _offset);
        _menuBarRow = Row("Menüleiste von macOS", "Jedes Widget ein eigener Eintrag in der Menüleiste. Aus: eine schwebende Leiste oben in der Mitte.", _menuBar);
        var fontSize = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _fontSize, _fontSizeText } };
        var settings = new StackPanel
        {
            Children =
            {
                Row("Widgets anzeigen", "Aus: ThixBar bleibt nur im Infobereich – die Werte werden weiter gelesen.", _show),
                _placementRow,
                _offsetRow,
                _menuBarRow,
                Row("Stil", "Kacheln heben jedes Widget leicht ab, schlicht wirkt wie die Symbole des Systems.", _style),
                Row("Schriftgröße", null, fontSize),
                Row("Abstand zwischen Widgets", null, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _spacing, _spacingText } }),
                Row("Im Vollbild ausblenden", "Bei Spielen, Präsentationen und Videos im Vollbild tritt die Leiste zur Seite.", _fullScreen, last: true),
            },
        };
        var previewCard = new Border
        {
            Padding = new Thickness(16, 14),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 10, Children = { new IconLabel { Icon = "eye", Text = "Live-Vorschau" }, _preview } },
        }.Use(Border.BackgroundProperty, "Mat.Surface2").Use(Border.BorderBrushProperty, "Mat.Border");
        var title = new TextBlock { Text = "Darstellung" }.Themed("MatText.PageTitle");
        var intro = new TextBlock
        {
            Text = "So sehen deine Widgets in der Taskleiste von Windows und in der Menüleiste des Mac aus. Ein Klick auf ein Widget öffnet sein Fenster, ein Rechtsklick sein Menü.",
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
        _placement.SelectionChanged += (_, _) => Apply(settings => settings with { Placement = (BarPlacement)Math.Max(0, _placement.SelectedIndex) });
        _offset.ValueChanged += (_, _) => Apply(settings => settings with { PlacementOffset = (int)(_offset.Value ?? 0) });
        _menuBar.IsCheckedChanged += (_, _) => Apply(settings => settings with { UseMenuBar = _menuBar.IsChecked == true });
        _style.SelectionChanged += (_, _) => Apply(settings => settings with { Style = (WidgetStyle)Math.Max(0, _style.SelectedIndex) });
        _fontSize.ValueChanged += (_, _) => Apply(settings => settings with { FontSize = _fontSize.Value });
        _spacing.ValueChanged += (_, _) => Apply(settings => settings with { Spacing = _spacing.Value });
        _fullScreen.IsCheckedChanged += (_, _) => Apply(settings => settings with { HideInFullScreen = _fullScreen.IsChecked == true });
        SettingsService.Changed += (_, _) => Ui.Post(Load);
        Load();
    }

    internal BarPreview Preview => _preview;

    public ComboBox PlacementBox => _placement;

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
            _placement.SelectedIndex = (int)settings.Placement;
            _offset.Value = settings.PlacementOffset;
            _menuBar.IsChecked = settings.UseMenuBar;
            _style.SelectedIndex = (int)settings.Style;
            _fontSize.Value = settings.FontSize;
            _fontSizeText.Text = $"{settings.FontSize.ToString("0.#", WidgetFormat.German)} pt";
            _spacing.Value = settings.Spacing;
            _spacingText.Text = $"{settings.Spacing:0} px";
            _fullScreen.IsChecked = settings.HideInFullScreen;
            _placementRow.IsVisible = _offsetRow.IsVisible = !OperatingSystem.IsMacOS();
            _offsetRow.IsVisible = !OperatingSystem.IsMacOS() && settings.Placement != BarPlacement.FloatingTop;
            _menuBarRow.IsVisible = OperatingSystem.IsMacOS();
            foreach (var control in new Control[] { _show, _placement, _offset, _menuBar, _style, _fontSize, _spacing, _fullScreen })
            {
                control.IsEnabled = !locked;
            }

            if (locked)
            {
                _message.Show("Die Einstellungen wurden von einem Administrator gesperrt (Richtlinie LockConfiguration).", InfoSeverity.Warning);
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
