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
/// The window of a widget, opened by a click in the bar: its icon, name and source with the switch "Aktiv", a tile per value (its name, the value
/// in its colour, a bar of its scale), the entities of Home Assistant behind the values with their controls (switch, dim, thermostat, cover,
/// scene, player), the curves of the last values with their legend, the details of the sources, a warning when a source does not answer (with
/// "Skript erlauben" for a script from another device), its quick actions and Aktualisieren · Bearbeiten · Ausblenden. It follows the widget
/// live while it is open.
/// </summary>
internal sealed class WidgetWindow : BarPopup
{
    private readonly Guid _widgetId;
    private readonly MatIcon _icon = new() { Size = 22 };
    private readonly TextBlock _name = new() { FontSize = MatTokens.Type.FsLg, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _source = new() { FontSize = MatTokens.Type.FsSm, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ToggleSwitch _enabled = new() { OnContent = T("Aktiv", "Active"), OffContent = T("Pausiert", "Paused"), VerticalAlignment = VerticalAlignment.Center };
    private readonly WrapPanel _tiles = new() { Orientation = Orientation.Horizontal };
    private readonly EnergyFlowView _energy = new();
    private readonly Border _energyCard = Card();
    private readonly EnergyDayView _energyDay = new();
    private readonly Border _energyDayCard = Card();
    private readonly StackPanel _entities = new() { Spacing = 0 };
    private readonly Border _entitiesCard = Card();
    private readonly HistoryChart _chart = new() { Height = 150 };
    private readonly WrapPanel _legend = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(58, 6, 0, 0) };
    private readonly Border _chartCard = Card();
    private readonly Grid _details = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 16, RowSpacing = 6 };
    private readonly Border _detailsCard = Card();
    private readonly InfoBar _message = new();
    private readonly Button _trustButton = PageLayout.Button("shield", T("Skript erlauben", "Allow script"));
    private readonly WrapPanel _quickActions = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _footer = new() { FontSize = MatTokens.Type.FsSm };
    private readonly Button _refresh = PageLayout.Button("refresh", T("Aktualisieren", "Refresh"));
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
        AutomationProperties.SetName(_enabled, T("Widget aktiv", "Widget active"));
        _enabled.IsCheckedChanged += (_, _) => SetEnabled(_enabled.IsChecked == true);

        _chartCard.Child = new StackPanel { Children = { _chart, _legend } };
        _energyCard.Child = _energy;
        _energyCard.IsVisible = false;
        _energyDayCard.Child = _energyDay;
        _energyDayCard.IsVisible = false;
        _entitiesCard.Child = _entities;
        _entitiesCard.Padding = new Thickness(12, 4);
        _detailsCard.Child = _details;
        _trustButton.IsVisible = false;
        _trustButton.Click += (_, _) => Trust();

        _refresh.Click += async (_, _) => await WidgetEngine.RefreshAsync(_widgetId);
        var edit = PageLayout.Button("edit", T("Bearbeiten", "Edit"));
        edit.Click += (_, _) =>
        {
            CloseOnce();
            App.Instance.ShowMainWindow(window => window.ShowWidget(_widgetId));
        };
        var hide = PageLayout.Button("eye-off", T("Ausblenden", "Hide"));
        ToolTip.SetTip(hide, T("Nur auf diesem Computer ausblenden – die anderen Geräte zeigen es weiter.", "Hide only on this computer – the other devices keep showing it."));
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
            Children = { header, _message, _trustButton, _energyCard, _energyDayCard, _tiles, _entitiesCard, _chartCard, _detailsCard, _quickActions, actions, _footer },
        };
        Opened += (_, _) => WidgetEngine.ReadingChanged += OnReading;
        Closed += (_, _) => WidgetEngine.ReadingChanged -= OnReading;
        Load();
    }

    public Guid WidgetId => _widgetId;

    public string ValueText => string.Join(" ", _tiles.Children.OfType<Border>().Select(tile => (tile.Tag as string) ?? ""));

    /// <summary>The entities with their controls (tests).</summary>
    public IReadOnlyList<EntityRow> EntityRows => _entities.Children.OfType<EntityRow>().ToList();

    public IReadOnlyList<Button> QuickActionButtons => _quickActions.Children.OfType<Button>().ToList();

    public HistoryChart Chart => _chart;

    /// <summary>The flow of the energy dashboard (an energy widget), or null.</summary>
    public EnergyFlowView? Energy => _energyCard.IsVisible ? _energy : null;

    /// <summary>The course of today under the flow (power curve, hours, key figures), or null.</summary>
    public EnergyDayView? EnergyDay => _energyDayCard.IsVisible ? _energyDay : null;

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
        _icon.Icon = widget.Look.Icon.Length > 0 ? widget.Look.Icon : Texts.SourceIcon(widget.PrimarySource);
        _name.Text = widget.Name;
        _source.Text = widget.Description.Length > 0 ? widget.Description : Texts.SourceLine(widget);
        _enabled.IsChecked = widget.IsEnabled;
        _enabled.IsEnabled = !Core.Business.AccessPolicy.IsConfigurationLocked;
        _loading = false;

        ShowTiles(widget, reading, history, dark);
        ShowEntities(reading);
        // the energy dashboard: its flow instead of the tiles (they would say the same)
        _energyCard.IsVisible = reading?.Energy is not null;
        if (reading?.Energy is { } flow)
        {
            _energy.Show(flow);
        }

        // under it the course of today (power curve and hours) – it says more than the curve of the last readings, which it replaces
        _energyDayCard.IsVisible = reading?.Energy is { } day && EnergyDayView.CanShow(day);
        if (_energyDayCard.IsVisible)
        {
            _energyDay.Show(reading!.Energy!);
        }

        var values = reading?.Values ?? [];
        var series = values.Select((value, index) => new ChartSeries(value.Key, WidgetFormat.SeriesColor(value, index), value.Max is null ? null : value.Min, value.Max)).ToList();
        var shared = widget.Look.SharedScale && values.Select(value => value.Unit).Distinct().Count() <= 1;
        _chart.Show(history, series, reading?.Unit ?? "", widget.Look.GraphStyle == GraphStyle.Columns ? GraphStyle.Columns : GraphStyle.Area, 2, shared);
        _chartCard.IsVisible = _chart.HasCurve && !_energyDayCard.IsVisible;
        _legend.Children.Clear();
        _legend.Margin = new Thickness(shared ? 58 : 8, 6, 0, 0);
        for (var index = 0; index < values.Count && values.Count > 1; index++)
        {
            if (history.All(point => point[values[index].Key] is null))
            {
                continue;
            }

            var swatch = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(3), Background = WidgetPalette.Brush(WidgetFormat.SeriesColor(values[index], index), dark), VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = values[index].Label.Length > 0 ? values[index].Label : F("Wert {0}", "Value {0}", index + 1), FontSize = MatTokens.Type.FsSm, VerticalAlignment = VerticalAlignment.Center };
            name.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            _legend.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 14, 0), Children = { swatch, name } });
        }

        _legend.IsVisible = _legend.Children.Count > 1;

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
            _message.Show(T("Dieses Widget enthält ein Skript oder Programm von einem anderen Gerät. Es läuft hier erst, wenn du es erlaubst.",
                "This widget contains a script or program from another device. It runs here only once you allow it."), InfoSeverity.Warning);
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
            ? F("Wird gelesen … · {0}", "Reading … · {0}", Texts.Interval(widget.IntervalSeconds))
            : F("Aktualisiert {0} · {1}", "Updated {0} · {1}", Texts.Ago(reading.Time), Texts.Interval(widget.IntervalSeconds))
              + (WidgetEngine.IsPaused ? T(" · alle Widgets pausiert", " · all widgets paused") : "");
    }

    /// <summary>A tile per value (at most eight): its name, the value in its colour, a bar of its scale when it has one.</summary>
    private void ShowTiles(Widget widget, WidgetReading? reading, IReadOnlyList<HistoryPoint> history, bool dark)
    {
        _tiles.Children.Clear();
        // with the energy flow on top, the tiles show only the values of other sources (each keeps its place for its colour)
        var all = reading?.Values ?? [];
        var shown = Enumerable.Range(0, all.Count).Where(index => reading?.Energy is null || all[index].Energy is null).ToList();
        _tiles.IsVisible = reading?.Energy is null || shown.Count > 0;
        var values = shown.Select(index => all[index]).ToList();
        if (values.Count == 0)
        {
            values = [new ValueReading { Text = reading is null ? "…" : "–", Color = WidgetColor.Muted, Status = reading?.Status ?? WidgetStatus.Unknown }];
            shown = [0];
        }

        var columns = values.Count switch { 1 => 1, 2 or 4 => 2, _ => 3 };
        var width = Math.Floor((440 - 10.0 * (columns - 1)) / columns);
        for (var place = 0; place < Math.Min(values.Count, 8); place++)
        {
            var value = values[place];
            var index = shown[place];
            var caption = value.Label.Length > 0 ? value.Label : reading is null ? T("Wert", "Value") : Texts.StatusName(value.Status);
            if (value.Status is WidgetStatus.Warning or WidgetStatus.Critical && value.Label.Length > 0)
            {
                caption += $" · {Texts.StatusName(value.Status)}";
            }

            var text = new TextBlock
            {
                Text = value.Text,
                FontSize = columns == 1 ? 22 : 18,
                FontWeight = FontWeight.SemiBold,
                Foreground = WidgetPalette.Brush(WidgetFormat.DisplayColor(value, widget.Look, index, chart: false), dark),
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") },
            };
            var label = new TextBlock { Text = caption, FontSize = MatTokens.Type.FsSm, TextTrimming = TextTrimming.CharacterEllipsis }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            var content = new StackPanel { Spacing = 2, Children = { label, text } };
            if (value.Error.Length > 0)
            {
                ToolTip.SetTip(text, value.Error);
            }

            if (value.Number is not null && (value.Max is not null || history.Count(point => point[value.Key] is not null) > 1))
            {
                var bar = new ValueBars { Margin = new Thickness(0, 6, 0, 0) };
                var color = WidgetPalette.ColorOf(WidgetFormat.DisplayColor(value, widget.Look, index, chart: true), dark);
                var ground = WidgetPalette.ColorOf(WidgetColor.Default, dark);
                bar.Show([(ValueScale.Fraction(value, history), color)], new Color(30, ground.R, ground.G, ground.B), 4);
                content.Children.Add(bar);
            }

            var tile = Card();
            tile.Tag = value.Text;
            tile.Width = width;
            tile.Margin = new Thickness(0, 0, (place + 1) % columns == 0 ? 0 : 10, 10);
            tile.Child = content;
            _tiles.Children.Add(tile);
        }
    }

    /// <summary>The entities of Home Assistant behind the values (one each, a room, the ones counted) with their controls.</summary>
    private void ShowEntities(WidgetReading? reading)
    {
        var entities = (reading?.Values ?? []).SelectMany(value => value.Entities).DistinctBy(entity => entity.EntityId).Take(40).ToList();
        var rows = EntityRows;
        if (rows.Count > 0 && rows.Select(row => row.Entity.EntityId).SequenceEqual(entities.Select(entity => entity.EntityId)))
        {
            // the same entities: each row takes its new state (a row the person is at keeps its own) – nothing is rebuilt under the pointer
            for (var index = 0; index < rows.Count; index++)
            {
                rows[index].Update(entities[index]);
            }

            return;
        }

        _entities.Children.Clear();
        foreach (var entity in entities)
        {
            if (_entities.Children.Count > 0)
            {
                _entities.Children.Add(new Border { Height = 1, Margin = new Thickness(28, 0, 0, 0) }.Use(Border.BackgroundProperty, "Mat.Border"));
            }

            var row = new EntityRow(entity);
            row.Acted += async (_, error) =>
            {
                if (error is not null)
                {
                    _message.Show(error, InfoSeverity.Error);
                    return;
                }

                _message.Hide();
                await Task.Delay(500);
                await WidgetEngine.RefreshAsync(_widgetId);
            };
            _entities.Children.Add(row);
        }

        _entitiesCard.IsVisible = entities.Count > 0;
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
        if (action.Kind == ActionKind.HomeAssistantDashboard)
        {
            CloseOnce();
            App.Instance.BarHost?.ShowDashboard(widget, action);
            return;
        }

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
