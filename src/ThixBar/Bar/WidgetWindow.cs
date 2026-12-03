using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// The window of a widget, opened by a click in the bar: its icon, name and source with the switch "Aktiv", the value in big tiles (download and
/// upload side by side), the curve of the last values, the details of its source, a warning when its source does not answer (with "Skript
/// erlauben" for a script from another device), its quick actions and Aktualisieren · Bearbeiten · Pausieren. It follows the widget live while
/// it is open.
/// </summary>
internal sealed class WidgetWindow : BarPopup
{
    private readonly Guid _widgetId;
    private readonly MatIcon _icon = new() { Size = 22 };
    private readonly TextBlock _name = new() { FontSize = MatTokens.Type.FsLg, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _source = new() { FontSize = MatTokens.Type.FsSm, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ToggleSwitch _enabled = new() { OnContent = "Aktiv", OffContent = "Pausiert", VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _tiles = new() { ColumnSpacing = 10 };
    private readonly HistoryChart _chart = new() { Height = 150 };
    private readonly Border _chartCard = Card();
    private readonly Grid _details = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 16, RowSpacing = 6 };
    private readonly Border _detailsCard = Card();
    private readonly InfoBar _message = new();
    private readonly Button _trustButton = PageLayout.Button("shield", "Skript erlauben");
    private readonly WrapPanel _quickActions = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _footer = new() { FontSize = MatTokens.Type.FsSm };
    private readonly Button _refresh = PageLayout.Button("refresh", "Aktualisieren");
    private bool _loading;

    public WidgetWindow(Guid widgetId)
    {
        _widgetId = widgetId;
        Title = "Widget";
        _source.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        _footer.Use(TextBlock.ForegroundProperty, "Mat.TextFaint");
        var iconTile = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(12), Child = _icon }.Use(Border.BackgroundProperty, "Mat.AccentSoft");
        _icon.Use(MatIcon.ForegroundProperty, "Mat.AccentText");
        var title = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { _name, _source } };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12 };
        header.Children.Add(iconTile);
        Grid.SetColumn(title, 1);
        header.Children.Add(title);
        Grid.SetColumn(_enabled, 2);
        header.Children.Add(_enabled);
        AutomationProperties.SetName(_enabled, "Widget aktiv");
        _enabled.IsCheckedChanged += (_, _) => SetEnabled(_enabled.IsChecked == true);

        _chartCard.Child = _chart;
        _detailsCard.Child = _details;
        _trustButton.IsVisible = false;
        _trustButton.Click += (_, _) => Trust();

        _refresh.Click += async (_, _) => await WidgetEngine.RefreshAsync(_widgetId);
        var edit = PageLayout.Button("edit", "Bearbeiten");
        edit.Click += (_, _) =>
        {
            CloseOnce();
            App.Instance.ShowMainWindow(window => window.ShowWidget(_widgetId));
        };
        var hide = PageLayout.Button("eye-off", "Hier ausblenden");
        ToolTip.SetTip(hide, "Nur auf diesem Computer ausblenden – die anderen Geräte zeigen es weiter.");
        hide.Click += (_, _) =>
        {
            Run(() => WidgetService.SetHiddenHere(_widgetId, true));
            CloseOnce();
        };
        var actions = new ActionBar { Children = { _refresh, edit, hide } };

        Body = new StackPanel
        {
            Width = 440,
            Margin = new Thickness(18, 16),
            Spacing = 12,
            Children = { header, _message, _trustButton, _tiles, _chartCard, _detailsCard, _quickActions, actions, _footer },
        };
        Opened += (_, _) => WidgetEngine.ReadingChanged += OnReading;
        Closed += (_, _) => WidgetEngine.ReadingChanged -= OnReading;
        Load();
    }

    public Guid WidgetId => _widgetId;

    public string ValueText => string.Join(" ", _tiles.Children.OfType<Border>().Select(tile => (tile.Tag as string) ?? ""));

    public IReadOnlyList<Button> QuickActionButtons => _quickActions.Children.OfType<Button>().ToList();

    public HistoryChart Chart => _chart;

    public InfoBar Message => _message;

    private static Border Card() => new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10), BorderThickness = new Thickness(1) }
        .Use(Border.BackgroundProperty, "Mat.Surface2").Use(Border.BorderBrushProperty, "Mat.Border");

    private void OnReading(object? sender, ReadingChange change)
    {
        if (change.Widget.Id == _widgetId)
        {
            Ui.Post(Load);
        }
    }

    private void Load()
    {
        if (WidgetService.Get(_widgetId) is not { } widget)
        {
            CloseOnce();
            return;
        }

        _loading = true;
        var reading = WidgetEngine.ReadingOf(_widgetId) ?? (widget.IsEnabled ? null : WidgetFormat.Paused(widget, Core.Infrastructure.AppClock.UtcNow));
        var history = WidgetEngine.HistoryOf(_widgetId);
        var dark = WidgetPalette.IsDark(this);
        Title = widget.Name;
        _icon.Icon = widget.Look.Icon.Length > 0 ? widget.Look.Icon : Texts.SourceIcon(widget.Source);
        _name.Text = widget.Name;
        _source.Text = widget.Description.Length > 0 ? widget.Description : Texts.SourceLine(widget);
        _enabled.IsChecked = widget.IsEnabled;
        _enabled.IsEnabled = !Core.Business.AccessPolicy.IsConfigurationLocked;
        _loading = false;

        ShowTiles(widget, reading, dark);
        var hasCurve = history.Count(point => point.Value is not null) >= 2;
        _chartCard.IsVisible = hasCurve;
        _chart.Show(history, widget.Look.ValueColor == WidgetColor.Default ? WidgetColor.Accent : widget.Look.ValueColor, widget.Look.SecondColor, reading?.Unit ?? "");

        _details.Children.Clear();
        _details.RowDefinitions.Clear();
        var details = reading?.Details ?? [];
        for (var index = 0; index < details.Count; index++)
        {
            _details.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = details[index].Label, FontSize = MatTokens.Type.FsSm }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            var value = new SelectableTextBlock { Text = details[index].Value, FontSize = MatTokens.Type.FsSm, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(label, index);
            Grid.SetRow(value, index);
            Grid.SetColumn(value, 1);
            _details.Children.Add(label);
            _details.Children.Add(value);
        }

        _detailsCard.IsVisible = details.Count > 0;
        var untrusted = ScriptTrust.CodeOf(widget).Count > 0 && !ScriptTrust.IsTrusted(widget);
        if (reading is { Status: WidgetStatus.Error } failed)
        {
            _message.Show(failed.Error, InfoSeverity.Error);
        }
        else if (untrusted)
        {
            _message.Show("Dieses Widget enthält ein Skript oder Programm von einem anderen Gerät. Es läuft hier erst, wenn du es erlaubst.", InfoSeverity.Warning);
        }
        else
        {
            _message.Hide();
        }

        _trustButton.IsVisible = untrusted && !Core.Business.AccessPolicy.AreScriptsDisabled;
        _quickActions.Children.Clear();
        foreach (var action in widget.QuickActions)
        {
            var button = PageLayout.Button(action.Icon.Length > 0 ? action.Icon : "play", action.Label);
            button.Margin = new Thickness(0, 0, 8, 8);
            button.Click += async (_, _) => await RunAsync(widget, action);
            _quickActions.Children.Add(button);
        }

        _quickActions.IsVisible = widget.QuickActions.Count > 0;
        _refresh.IsVisible = widget.QuickActions.All(action => action.Kind != ActionKind.Refresh);
        _footer.Text = reading is null
            ? $"Wird gelesen … · {Texts.Interval(widget.IntervalSeconds)}"
            : $"Aktualisiert {Texts.Ago(reading.Time)} · {Texts.Interval(widget.IntervalSeconds)}{(WidgetEngine.IsPaused ? " · alle Widgets pausiert" : "")}";
    }

    /// <summary>The value in big tiles: one per group of the text (download and upload side by side), with the status as a word.</summary>
    private void ShowTiles(Widget widget, WidgetReading? reading, bool dark)
    {
        _tiles.Children.Clear();
        _tiles.ColumnDefinitions.Clear();
        var segments = reading?.Segments.Where(segment => segment.Text != widget.Look.Label || reading.Segments.Count == 1).ToList() ?? [new ReadingSegment("…", WidgetColor.Muted)];
        if (segments.Count == 0)
        {
            segments = [new ReadingSegment("–", WidgetColor.Muted)];
        }

        for (var index = 0; index < Math.Min(segments.Count, 3); index++)
        {
            _tiles.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var segment = segments[index];
            var caption = segments.Count > 1 && index < 2 && widget.Source is WidgetSource.UniFi or WidgetSource.System && reading?.Value2 is not null
                ? index == 0 ? "Download" : "Upload"
                : reading is null ? "Wert" : Texts.StatusName(reading.Status);
            var value = new TextBlock
            {
                Text = segment.Text,
                FontSize = 22,
                FontWeight = FontWeight.SemiBold,
                Foreground = WidgetPalette.Brush(segment.Color == WidgetColor.Default ? WidgetColor.Default : segment.Color, dark),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var label = new TextBlock { Text = caption, FontSize = MatTokens.Type.FsSm }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            var tile = Card();
            tile.Tag = segment.Text;
            tile.Child = new StackPanel { Spacing = 2, Children = { label, value } };
            Grid.SetColumn(tile, index);
            _tiles.Children.Add(tile);
        }
    }

    private void SetEnabled(bool enabled)
    {
        if (_loading)
        {
            return;
        }

        Run(() => WidgetService.SetEnabled(_widgetId, enabled));
    }

    private void Trust()
    {
        if (WidgetService.Get(_widgetId) is not { } widget)
        {
            return;
        }

        Run(() => WidgetService.TrustScripts(widget.Id));
        _ = WidgetEngine.RefreshAsync(widget.Id);
        Load();
    }

    private async Task RunAsync(Widget widget, WidgetAction action)
    {
        try
        {
            var result = await ActionService.RunAsync(widget, action);
            if (result.Length > 0)
            {
                _message.Show(result, InfoSeverity.Success);
            }
        }
        catch (BusinessException exception)
        {
            _message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (BusinessException exception)
        {
            _message.Show(exception.Message, InfoSeverity.Error);
        }
    }
}
