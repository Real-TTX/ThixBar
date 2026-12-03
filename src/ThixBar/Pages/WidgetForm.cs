using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MatDesktop;
using ThixBar.Bar;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;
using ThixBar.Dialogs;

namespace ThixBar.Pages;

/// <summary>
/// The create/update page of a widget – a control with its values: tabs Allgemein | Werte | Darstellung | Aktionen, under them the live preview
/// (the widget on a Windows task bar and in a macOS menu bar, as it is being made) with "Jetzt testen"; values of this computer are read again
/// every two seconds while the page is open, so a curve fills. Werte: a card per value (<see cref="ValueEditor"/>), "Wert hinzufügen", the secret
/// header of the web values. Darstellung: the control (text, on top of each other, curve, bars, rings, switch) with only its settings, icon,
/// label, the colours (theme or own) and the font. Buttons Speichern, Jetzt testen, Zurück … Löschen. The business layer checks everything; an
/// error shows at its field (on its tab, in its value).
/// </summary>
public sealed class WidgetForm : UserControl
{
    private static readonly WidgetVisual[] Visuals = Enum.GetValues<WidgetVisual>();

    private readonly TextBlock _title = new();
    private readonly TextBlock _subtitle = new();
    private readonly InfoBar _message = new();
    private readonly TabControl _tabs = new();

    // Allgemein
    private readonly TextBox _name = FormFields.TextBox("z. B. CPU, Netzwerk, Wohnzimmer");
    private readonly TextBox _description = FormFields.TextBox("Was das Widget zeigt (die zweite Zeile in Listen und im Fenster)");
    private readonly CheckBox _enabled = FormFields.Check("Aktiv – auf allen Geräten lesen und zeigen");
    private readonly ComboBox _platforms = new() { ItemsSource = Enum.GetValues<WidgetPlatforms>().Select(Texts.PlatformName).ToList(), MinWidth = 260 };
    private readonly NumericUpDown _interval = new() { Minimum = WidgetService.MinIntervalSeconds, Maximum = WidgetService.MaxIntervalSeconds, Increment = 5, FormatString = "0", MinWidth = 160 };

    // Werte
    private readonly StackPanel _values = new();
    private readonly Button _addValue = PageLayout.Button("plus", "Wert hinzufügen");
    private readonly TextBox _headerValue = new() { PasswordChar = '●', Watermark = "Bleibt auf diesem Computer" };
    private readonly MatFormField _headerValueField;
    private readonly Button _trust = PageLayout.Button("shield", "Skript erlauben");

    // Darstellung
    private readonly ComboBox _visual = new() { ItemsSource = Visuals, MinWidth = 260 };
    private readonly ComboBox _graphStyle = new() { ItemsSource = Enum.GetValues<GraphStyle>().Select(Texts.GraphStyleName).ToList(), MinWidth = 200 };
    private readonly ComboBox _textPlacement = new() { ItemsSource = Enum.GetValues<TextPlacement>().Select(Texts.TextPlacementName).ToList(), MinWidth = 200 };
    private readonly NumericUpDown _chartWidth = new() { Minimum = 16, Maximum = 240, Increment = 4, FormatString = "0", MinWidth = 130 };
    private readonly NumericUpDown _graphPoints = new() { Minimum = 10, Maximum = WidgetEngine.HistoryLength, Increment = 5, FormatString = "0", MinWidth = 130 };
    private readonly NumericUpDown _thickness = new() { Minimum = 1, Maximum = 12, Increment = 0.5m, FormatString = "0.#", MinWidth = 130 };
    private readonly CheckBox _sharedScale = FormFields.Check("Eine Skala für alle Werte (sonst jeder Wert seine eigene)");
    private readonly MatFormField _graphStyleField;
    private readonly MatFormField _chartWidthField;
    private readonly MatFormField _graphPointsField;
    private readonly MatFormField _thicknessField;
    private readonly MatFormField _textPlacementField;
    private readonly IconChoice _icon = new();
    private readonly CheckBox _showIcon = FormFields.Check("Symbol zeigen");
    private readonly TextBox _label = FormFields.TextBox("z. B. CPU");
    private readonly ColorChoice _iconColor = new("Farbe des Symbols");
    private readonly ColorChoice _labelColor = new("Farbe der Beschriftung");
    private readonly ColorChoice _textColor = new("Farbe des Texts");
    private readonly ColorChoice _background = new("Hintergrund", allowNone: true);
    private readonly ColorChoice _track = new("Grund von Kurve, Balken und Ring", allowNone: true);
    private readonly NumericUpDown _fontSize = new() { Minimum = 0, Maximum = 24, Increment = 0.5m, FormatString = "0.#", MinWidth = 130 };
    private readonly CheckBox _bold = FormFields.Check("Werte fett");
    private readonly CheckBox _compact = FormFields.Check("Kompakt (enger)");

    // Aktionen
    private readonly ActionEditor _click = new(isQuick: false, field: "Click");
    private readonly StackPanel _quickActions = new() { Spacing = 10 };
    private readonly Button _addQuickAction = PageLayout.Button("plus", "Schnellaktion hinzufügen");

    // Vorschau und Knöpfe
    private readonly BarPreview _preview = new(live: false);
    private readonly TextBlock _previewState = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _saveButton = PageLayout.Primary("save", "Speichern");
    private readonly Button _testButton = PageLayout.Button("play", "Jetzt testen");
    private readonly Button _deleteButton = PageLayout.Delete();
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly List<HistoryPoint> _previewHistory = [];
    private Widget? _widget;
    private IReadOnlyList<ValueResult>? _lastResults;
    private string _lastSourceKey = "";
    private WidgetReading? _lastReading;
    private string _templateId = "";

    /// <summary>The version the previews of this opening of the form share: the widths they keep, not those of another widget's preview.</summary>
    private DateTimeOffset _previewVersion;
    private bool _loading;
    private CancellationTokenSource? _test;

    public WidgetForm()
    {
        this.Use(BackgroundProperty, "Mat.Surface");
        AutomationProperties.SetName(_name, "Name des Widgets");
        AutomationProperties.SetName(_visual, "Darstellung");
        _visual.ItemTemplate = new FuncDataTemplate<WidgetVisual>((visual, _) => new IconLabel { Icon = Texts.VisualIcon(visual), Text = Texts.VisualName(visual) });
        _headerValueField = FormFields.Field("Wert des Headers", _headerValue, "WebSecret", "Für die Web-Werte ohne Datenquelle, die einen Header senden – er bleibt auf diesem Computer (nie in der Cloud).");

        var general = FormFields.Column(
            FormFields.Field("Name", _name, nameof(WidgetInput.Name)),
            FormFields.Field("Beschreibung", _description, nameof(WidgetInput.Description)),
            FormFields.Field("Aktualisieren alle … Sekunden", _interval, nameof(WidgetInput.IntervalSeconds), "Alle Werte des Widgets werden zusammen gelesen."),
            FormFields.Field("Systeme", _platforms, "Platforms", "Auf welchen Computern es läuft – ein PowerShell-Skript zum Beispiel nur unter Windows."),
            _enabled);

        _addValue.Click += (_, _) =>
        {
            var editor = AddValue(new WidgetValue { Source = WidgetSource.System, Look = new ValueLook() });
            foreach (var other in ValueEditors.Where(other => other != editor))
            {
                other.IsExpanded = false;
            }

            OnSourceChanged();
        };
        _trust.Click += (_, _) => Trust();
        var valuesIntro = new TextBlock
        {
            Text = "Ein Widget zeigt einen oder mehrere Werte – jeder mit seiner Quelle: zum Beispiel drei Entitäten derselben Home-Assistant-Datenquelle, Download und Upload, mehrere Laufwerke.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 10),
            MaxWidth = 680,
            HorizontalAlignment = HorizontalAlignment.Left,
        }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var values = new StackPanel
        {
            MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Left,
            Children = { valuesIntro, _trust, _values, _addValue, FormFields.Column(_headerValueField) },
        };

        _graphStyleField = FormFields.Field("Kurve", _graphStyle, "GraphStyle");
        _chartWidthField = FormFields.Field("Breite (Pixel)", _chartWidth, "Chart");
        _graphPointsField = FormFields.Field("Messungen in der Kurve", _graphPoints, "Chart");
        _thicknessField = FormFields.Field("Stärke (Pixel)", _thickness, "Chart");
        _textPlacementField = FormFields.Field("Text", _textPlacement, "TextPlacement");
        var visualOptions = new WrapPanel { Orientation = Orientation.Horizontal, Children = { Spaced(_graphStyleField), Spaced(_textPlacementField), Spaced(_chartWidthField), Spaced(_graphPointsField), Spaced(_thicknessField) } };
        var colors = new WrapPanel
        {
            Children = { Labelled("Symbol", _iconColor), Labelled("Beschriftung", _labelColor), Labelled("Text", _textColor), Labelled("Hintergrund", _background), Labelled("Grund", _track) },
        };
        var look = FormFields.Column(
            FormFields.Field("Darstellung", _visual, "Visual", "Wie das Widget seine Werte zeigt – die Werte selbst (Farbe, Format, Skala) stellst du unter „Werte“ ein."),
            visualOptions,
            _sharedScale,
            FormFields.Field("Symbol", _icon, "Icon"),
            _showIcon,
            FormFields.Field("Beschriftung", _label, "Label", "Ein Wort vor den Werten."),
            FormFields.Field("Farben", colors, "Colors", "Automatisch folgt der Taskleiste (hell und dunkel); eine eigene Farbe bleibt in beiden gleich."),
            FormFields.Field("Schriftgröße", _fontSize, "FontSize", "0: die Größe der Leiste (Darstellung › Schriftgröße)."),
            _bold,
            _compact);

        _addQuickAction.Click += (_, _) =>
        {
            AddQuickAction(new WidgetAction { Kind = ActionKind.OpenUrl });
            SchedulePreview();
        };
        var actions = FormFields.Column(
            _click,
            new TextBlock { Text = "Schnellaktionen im Fenster des Widgets", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 14, 0, 8) },
            _quickActions,
            _addQuickAction);

        _tabs.ItemsSource = new[]
        {
            PageLayout.Tab("Allgemein", general),
            PageLayout.Tab("Werte", values),
            PageLayout.Tab("Darstellung", look),
            PageLayout.Tab("Aktionen", actions),
        };

        _previewState.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var previewHead = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        previewHead.Children.Add(new IconLabel { Icon = "eye", Text = "Live-Vorschau" });
        var previewCard = new Border
        {
            Padding = new Thickness(16, 12),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 12, 0, 0),
            Child = new StackPanel { Spacing = 10, Children = { previewHead, _preview, _previewState } },
        }.Use(Border.BackgroundProperty, "Mat.Surface2").Use(Border.BorderBrushProperty, "Mat.Border");
        var body = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        body.Children.Add(_tabs);
        Grid.SetRow(previewCard, 1);
        body.Children.Add(previewCard);

        _saveButton.IsDefault = true;
        _saveButton.Click += (_, _) =>
        {
            if (Save() is { } widget)
            {
                CancelTest();
                Closed?.Invoke(this, new FormResult($"Das Widget „{widget.Name}“ ist gespeichert.", widget.Id));
            }
        };
        _testButton.Click += async (_, _) => await TestAsync();
        var back = PageLayout.Back();
        back.Click += (_, _) =>
        {
            CancelTest();
            Closed?.Invoke(this, null);
        };
        _deleteButton.Click += async (_, _) => await DeleteAsync();
        Content = PageLayout.Form(PageLayout.Header(_title, _subtitle), _message, body, new ActionBar { Children = { _saveButton, _testButton, back, _deleteButton } });

        // a choice shows at once, typing after a short pause
        _visual.SelectionChanged += (_, _) =>
        {
            ApplyVisibility();
            PreviewNow();
        };
        foreach (var box in new[] { _name, _label })
        {
            box.TextChanged += (_, _) => SchedulePreview();
        }

        foreach (var box in new ComboBox[] { _icon, _graphStyle, _textPlacement, _platforms })
        {
            box.SelectionChanged += (_, _) => PreviewNow();
        }

        foreach (var number in new[] { _chartWidth, _graphPoints, _thickness, _fontSize })
        {
            number.ValueChanged += (_, _) => SchedulePreview();
        }

        foreach (var color in new[] { _iconColor, _labelColor, _textColor, _background, _track })
        {
            color.Changed += (_, _) => PreviewNow();
        }

        foreach (var check in new[] { _showIcon, _sharedScale, _bold, _compact, _enabled })
        {
            check.IsCheckedChanged += (_, _) => PreviewNow();
        }

        _headerValue.TextChanged += (_, _) => OnSourceChanged();
        _click.Changed += (_, _) => SchedulePreview();
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            UpdatePreview();
        };
        _liveTimer.Tick += async (_, _) =>
        {
            if (IsLocal() && IsEffectivelyVisible && _test is null)
            {
                await TestAsync(quiet: true);
            }
        };
        AttachedToVisualTree += (_, _) => _liveTimer.Start();
        DetachedFromVisualTree += (_, _) => _liveTimer.Stop();
    }

    /// <summary>The form was left: what to tell on the list (and which widget to select), or null ("Zurück").</summary>
    public event EventHandler<FormResult?>? Closed;

    public TabControl Tabs => _tabs;

    public InfoBar Message => _message;

    public TextBox NameBox => _name;

    internal IReadOnlyList<ValueEditor> ValueEditors => _values.Children.OfType<ValueEditor>().ToList();

    public Button AddValueButton => _addValue;

    public ComboBox VisualBox => _visual;

    public ComboBox GraphStyleBox => _graphStyle;

    public NumericUpDown ChartWidthBox => _chartWidth;

    internal ColorChoice BackgroundBox => _background;

    internal ColorChoice TextColorBox => _textColor;

    /// <summary>The first value's source, metric, script and data source (the tests of a widget with one value).</summary>
    public ComboBox SourceBox => ValueEditors[0].SourceBox;

    public ComboBox MetricBox => ValueEditors[0].MetricBox;

    public TextBox ScriptBox => ValueEditors[0].ScriptBox;

    public TextBox FormatBox => ValueEditors[0].FormatBox;

    public ComboBox ConnectionBox => ValueEditors[0].ConnectionBox;

    public TextBox LabelBox => _label;

    public Button SaveButton => _saveButton;

    public Button TestButton => _testButton;

    public Button TrustButton => _trust;

    public Button DeleteButton => _deleteButton;

    internal BarPreview Preview => _preview;

    public string PreviewState => _previewState.Text ?? "";

    internal IReadOnlyList<ActionEditor> QuickActionEditors => _quickActions.Children.OfType<ActionEditor>().ToList();

    public Widget? Current => _widget;

    /// <summary>Shows a widget (null: a new one) with the input of the form (from the widget, a template or empty).</summary>
    public void Load(Widget? widget, WidgetInput input)
    {
        // a test of the widget shown before must not land in this one
        _test?.Cancel();
        _test = null;
        _loading = true;
        _widget = widget;
        _templateId = input.TemplateId;
        _lastResults = null;
        _lastSourceKey = "";
        _previewHistory.Clear();
        _previewVersion = AppClock.UtcNow;
        if (widget is not null)
        {
            // the curve of the bar goes on in the preview
            _previewHistory.AddRange(WidgetEngine.HistoryOf(widget.Id));
        }

        _lastReading = widget is null ? null : WidgetEngine.ReadingOf(widget.Id);
        _message.Hide();
        FormErrors.ShowError(this, null, "");

        _name.Text = input.Name;
        _description.Text = input.Description;
        _enabled.IsChecked = input.IsEnabled;
        _platforms.SelectedIndex = (int)input.Platforms;
        _interval.Value = input.IntervalSeconds;
        _headerValue.Text = input.WebSecret;
        _values.Children.Clear();
        foreach (var value in input.Values.DefaultIfEmpty(new WidgetValue()))
        {
            AddValue(value);
        }

        foreach (var editor in ValueEditors.Skip(1))
        {
            editor.IsExpanded = ValueEditors.Count <= 2;
        }

        var look = input.Look;
        _visual.SelectedItem = look.Visual;
        _graphStyle.SelectedIndex = (int)look.GraphStyle;
        _textPlacement.SelectedIndex = (int)look.TextPlacement;
        _chartWidth.Value = look.ChartWidth;
        _graphPoints.Value = look.GraphPoints;
        _thickness.Value = (decimal)look.Thickness;
        _sharedScale.IsChecked = look.SharedScale;
        _icon.Icon = look.Icon;
        _showIcon.IsChecked = look.ShowIcon;
        _label.Text = look.Label;
        _iconColor.Color = look.IconColor;
        _labelColor.Color = look.LabelColor;
        _textColor.Color = look.TextColor;
        _background.Color = look.Background;
        _track.Color = look.TrackColor;
        _fontSize.Value = (decimal)look.FontSize;
        _bold.IsChecked = look.Bold;
        _compact.IsChecked = look.Compact;

        _click.Load(input.Click);
        _quickActions.Children.Clear();
        foreach (var action in input.QuickActions)
        {
            AddQuickAction(action);
        }

        _title.Text = widget is null ? "Neues Widget" : widget.Name;
        _subtitle.Text = widget is null
            ? input.TemplateId.Length > 0 && TemplateService.Find(input.TemplateId) is { } template ? $"Aus der Vorlage „{template.Name}“ – {template.Description}" : "Ein Widget für die Taskleiste und die Menüleiste – mit ThixCloud auf allen Geräten."
            : $"{Texts.SourceLine(widget)} · {Texts.CloudState(widget.SyncState)}";
        _deleteButton.IsVisible = widget is not null;
        var locked = AccessPolicy.IsConfigurationLocked;
        _saveButton.IsEnabled = _deleteButton.IsEnabled = !locked;
        if (locked)
        {
            _message.Show("Die Einstellungen wurden von einem Administrator gesperrt (Richtlinie LockConfiguration).", InfoSeverity.Warning);
        }

        _tabs.SelectedIndex = 0;
        _loading = false;
        _previewState.Text = _lastReading is { } shown
            ? $"Werte aus der Leiste, gelesen {Texts.Ago(shown.Time)} – „Jetzt testen“ liest die Quellen neu."
            : "„Jetzt testen“ liest die Quellen einmal und zeigt hier die Werte.";
        ApplyVisibility();
        if (_lastReading is { } known)
        {
            ShowReadingsInCards(known);
        }

        UpdatePreview();
        if (IsLocal() || widget is not null && _lastReading is null && input.Values.All(value => value.Source != WidgetSource.Script))
        {
            _ = TestAsync();
        }

        Dispatcher.UIThread.Post(() => _name.Focus(), DispatcherPriority.Loaded);
    }

    public WidgetInput Read() => new()
    {
        Name = _name.Text ?? "",
        Description = _description.Text ?? "",
        IsEnabled = _enabled.IsChecked == true,
        Platforms = (WidgetPlatforms)Math.Max(0, _platforms.SelectedIndex),
        TemplateId = _widget?.TemplateId ?? _templateId,
        IntervalSeconds = (int)(_interval.Value ?? 30),
        Values = ValueEditors.Select(editor => editor.Read()).ToList(),
        WebSecret = ValueEditors.Any(editor => editor.HasOwnHeader) ? _headerValue.Text ?? "" : "",
        Look = new WidgetLook
        {
            Visual = _visual.SelectedItem is WidgetVisual visual ? visual : WidgetVisual.Text,
            GraphStyle = (GraphStyle)Math.Max(0, _graphStyle.SelectedIndex),
            TextPlacement = (TextPlacement)Math.Max(0, _textPlacement.SelectedIndex),
            ChartWidth = (int)(_chartWidth.Value ?? 46),
            GraphPoints = (int)(_graphPoints.Value ?? 40),
            Thickness = (double)(_thickness.Value ?? 1.5m),
            SharedScale = _sharedScale.IsChecked == true,
            Icon = _icon.Icon,
            ShowIcon = _showIcon.IsChecked == true,
            Label = _label.Text ?? "",
            IconColor = _iconColor.Color,
            LabelColor = _labelColor.Color,
            TextColor = _textColor.Color,
            Background = _background.Color,
            TrackColor = _track.Color,
            FontSize = (double)(_fontSize.Value ?? 0),
            Bold = _bold.IsChecked == true,
            Compact = _compact.IsChecked == true,
        },
        Click = _click.Read(),
        QuickActions = QuickActionEditors.Select(editor => editor.Read()).ToList(),
    };

    /// <summary>Creates or updates the widget; null when the business layer refused it (the error shows at its field).</summary>
    public Widget? Save()
    {
        FormErrors.ShowError(this, null, "");
        _message.Hide();
        try
        {
            var input = Read();
            var widget = _widget is null ? WidgetService.Create(input) : WidgetService.Update(_widget.Id, input);
            _widget = widget;
            _title.Text = widget.Name;
            _deleteButton.IsVisible = true;
            return widget;
        }
        catch (BusinessException exception)
        {
            ShowError(exception);
            return null;
        }
    }

    internal void SetTemplate(string templateId) => _templateId = templateId;

    /// <summary>"Jetzt testen": reads the values as the form has them and shows them in the preview.</summary>
    public Task TestAsync() => TestAsync(quiet: false);

    private async Task TestAsync(bool quiet)
    {
        _test?.Cancel();
        var test = _test = new CancellationTokenSource();
        if (!quiet)
        {
            FormErrors.ShowError(this, null, "");
            _previewState.Text = "Wird gelesen …";
        }

        try
        {
            var input = Read();
            var (reading, results) = await WidgetEngine.TestAsync(input, _widget?.Id, test.Token);
            if (test.IsCancellationRequested || _test != test)
            {
                return;
            }

            _lastResults = results;
            _lastSourceKey = SourceKey(input);
            _lastReading = reading;
            if (reading.Values.Any(value => value.Number is not null))
            {
                _previewHistory.Add(HistoryPoint.Of(reading));
                if (_previewHistory.Count > WidgetEngine.HistoryLength)
                {
                    _previewHistory.RemoveAt(0);
                }
            }

            ShowPreview(WidgetService.Preview(input, _widget?.Id) with { UpdateDate = _previewVersion }, reading);
            ShowReadingsInCards(reading);

            _previewState.Text = reading.Status == WidgetStatus.Error
                ? $"Die Quellen antworten nicht: {reading.Error}"
                : $"Gelesen um {reading.Time.ToLocalTime():HH:mm:ss} · {reading.Text}{(IsLocal() ? " · liest alle 2 s neu, solange die Seite offen ist" : "")}";
        }
        catch (BusinessException exception)
        {
            if (!quiet)
            {
                _previewState.Text = exception.Message;
                ShowError(exception);
            }
        }
        catch (OperationCanceledException)
        {
            // a newer test runs
        }
        finally
        {
            if (_test == test)
            {
                _test = null;
            }
        }
    }

    /// <summary>Each card shows what its value read – a value "every drive" all its drives ("C: 63 % · D: 26 %").</summary>
    private void ShowReadingsInCards(WidgetReading reading)
    {
        var editors = ValueEditors;
        for (var index = 0; index < editors.Count; index++)
        {
            var own = reading.Values.Where(value => value.ValueIndex == index).ToList();
            editors[index].ShowReading(own.Count switch
            {
                0 => null,
                1 => own[0],
                _ => own[0] with { Text = string.Join(" · ", own.Select(value => value.Label.Length > 0 ? $"{value.Label} {value.Text}" : value.Text)) },
            });
        }
    }

    /// <summary>The error at its field: the value that holds it unfolds, its tab shows.</summary>
    private void ShowError(BusinessException exception)
    {
        var field = exception.Field ?? "";
        var dot = field.IndexOf('.', StringComparison.Ordinal);
        if (field.StartsWith("Value", StringComparison.Ordinal) && dot > 5 && int.TryParse(field[5..dot], out var index)
            && ValueEditors.ElementAtOrDefault(index) is { } editor)
        {
            editor.IsExpanded = true;
        }

        PageLayout.ShowError(this, _tabs, _message, exception);
    }

    private ValueEditor AddValue(WidgetValue value)
    {
        var editor = new ValueEditor(_values.Children.Count);
        editor.Load(value);
        editor.Changed += (_, _) => PreviewNow();
        editor.SourceChanged += (_, _) => OnSourceChanged();
        editor.MoveRequested += (_, delta) => MoveValue(editor, delta);
        editor.RemoveRequested += (_, _) =>
        {
            _values.Children.Remove(editor);
            Renumber();
            OnSourceChanged();
        };
        editor.NewConnectionRequested += async (_, kind) => await NewConnectionAsync(kind);
        _values.Children.Add(editor);
        Renumber();
        return editor;
    }

    private void MoveValue(ValueEditor editor, int delta)
    {
        var index = _values.Children.IndexOf(editor);
        var target = Math.Clamp(index + delta, 0, _values.Children.Count - 1);
        if (target == index)
        {
            return;
        }

        _values.Children.RemoveAt(index);
        _values.Children.Insert(target, editor);
        Renumber();
        OnSourceChanged();
    }

    private void Renumber()
    {
        var editors = ValueEditors;
        for (var index = 0; index < editors.Count; index++)
        {
            editors[index].Index = index;
            editors[index].SetMoveButtons(index > 0, index < editors.Count - 1, editors.Count > 1);
        }

        _addValue.IsEnabled = editors.Count < WidgetService.MaxValues;
        ApplyVisibility();
    }

    private void CancelTest()
    {
        _test?.Cancel();
        _test = null;
    }

    private void PreviewNow()
    {
        if (!_loading)
        {
            _previewTimer.Stop();
            UpdatePreview();
        }
    }

    private void SchedulePreview()
    {
        if (_loading)
        {
            return;
        }

        _previewTimer.Stop();
        _previewTimer.Start();
    }

    /// <summary>The preview with the look as it is now: the last answers of the sources made again with the new look (no source asked).</summary>
    private void UpdatePreview()
    {
        WidgetInput input;
        Widget preview;
        try
        {
            input = Read() with { Name = (_name.Text ?? "").Trim().Length > 0 ? _name.Text! : "Widget" };
            preview = WidgetService.Preview(input, _widget?.Id) with { UpdateDate = _previewVersion };
        }
        catch (BusinessException)
        {
            return;
        }

        WidgetReading reading;
        if (_lastResults is { } results && _lastSourceKey == SourceKey(input) && results.Count == preview.Values.Count)
        {
            reading = WidgetFormat.Compose(preview, results.Select((result, index) => result with { Value = preview.Values[index] }).ToList(), AppClock.UtcNow);
        }
        else if (_lastReading is { } last && _lastSourceKey.Length == 0)
        {
            reading = last;
        }
        else
        {
            reading = new WidgetReading
            {
                WidgetId = preview.Id,
                Segments = [new ReadingSegment(preview.Look.Label.Length > 0 ? preview.Look.Label : "Jetzt testen", WidgetColor.Muted)],
                Values = preview.Values.Select(value => new ValueReading { Label = value.Label, Text = "…", Color = WidgetColor.Muted }).ToList(),
            };
        }

        ShowPreview(preview, reading);
    }

    private void ShowPreview(Widget widget, WidgetReading reading)
    {
        IReadOnlyList<HistoryPoint> history = _previewHistory.ToList();
        _preview.Show([widget], _ => reading, _ => history);
    }

    private void OnSourceChanged()
    {
        ApplyVisibility();
        if (_loading)
        {
            return;
        }

        _lastResults = null;
        _lastReading = null;
        _lastSourceKey = "";
        _previewHistory.Clear();
        if (IsLocal())
        {
            _ = TestAsync(quiet: true);
        }
        else
        {
            SchedulePreview();
        }
    }

    /// <summary>Every value comes from this computer or the clock: reading costs nothing, the preview reads again and again.</summary>
    private bool IsLocal() => ValueEditors.Count > 0 && ValueEditors.All(editor => editor.Source is WidgetSource.System or WidgetSource.Clock);

    /// <summary>Only the settings of the chosen control show; the secret header only with a web value that sends one.</summary>
    private void ApplyVisibility()
    {
        var visual = _visual.SelectedItem is WidgetVisual chosen ? chosen : WidgetVisual.Text;
        _graphStyleField.IsVisible = _graphPointsField.IsVisible = _sharedScale.IsVisible = visual == WidgetVisual.Graph;
        _chartWidthField.IsVisible = visual is WidgetVisual.Graph or WidgetVisual.Bars;
        _thicknessField.IsVisible = visual is WidgetVisual.Graph or WidgetVisual.Bars or WidgetVisual.Gauge;
        _textPlacementField.IsVisible = visual is WidgetVisual.Graph or WidgetVisual.Bars or WidgetVisual.Gauge or WidgetVisual.Switch;
        _thicknessField.Label = visual == WidgetVisual.Graph ? "Linienstärke (Pixel)" : visual == WidgetVisual.Bars ? "Höhe eines Balkens (Pixel)" : "Stärke des Rings (Pixel)";
        _headerValueField.IsVisible = ValueEditors.Any(editor => editor.HasOwnHeader);
        var untrusted = _widget is { } widget && ScriptTrust.CodeOf(widget).Count > 0 && !ScriptTrust.IsTrusted(widget);
        _trust.IsVisible = untrusted && !AccessPolicy.AreScriptsDisabled;
        SchedulePreview();
    }

    private void Trust()
    {
        if (_widget is null)
        {
            return;
        }

        try
        {
            WidgetService.TrustScripts(_widget.Id);
            _widget = WidgetService.Get(_widget.Id);
            _message.Show("Die Skripte laufen jetzt auch auf diesem Computer.", InfoSeverity.Success);
            ApplyVisibility();
        }
        catch (BusinessException exception)
        {
            _message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    private void AddQuickAction(WidgetAction action)
    {
        var editor = new ActionEditor(isQuick: true, field: "QuickActions");
        editor.Load(action);
        editor.Changed += (_, _) => SchedulePreview();
        editor.RemoveRequested += (_, _) =>
        {
            _quickActions.Children.Remove(editor);
            _addQuickAction.IsEnabled = true;
            SchedulePreview();
        };
        _quickActions.Children.Add(editor);
        _addQuickAction.IsEnabled = _quickActions.Children.Count < WidgetService.MaxQuickActions;
    }

    private async Task NewConnectionAsync(ConnectionKind kind)
    {
        if (await ConfirmDialog.AskAsync(Ui.WindowOf(this), "Neue Datenquelle anlegen?",
                "Das Widget ist noch nicht gespeichert. Speichere es zuerst – oder lege die Datenquelle jetzt an und komm danach hierher zurück.", "Datenquelle anlegen")
            && Ui.WindowOf(this) is MainWindow window)
        {
            window.ShowNewConnection(kind);
        }
    }

    private static Control Labelled(string label, Control control) => new StackPanel
    {
        Spacing = 4,
        Margin = new Thickness(0, 0, 14, 6),
        Children = { new TextBlock { Text = label, FontSize = MatTokens.Type.FsSm }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted"), control },
    };

    private static Control Spaced(Control control)
    {
        control.Margin = new Thickness(0, 0, 14, 0);
        return control;
    }

    /// <summary>What the sources depend on (the preview may reuse the last answers as long as this stays).</summary>
    private static string SourceKey(WidgetInput input) => System.Text.Json.JsonSerializer.Serialize(new object[]
    {
        input.Values.Select(value => value with { Label = "", Look = new ValueLook() }).ToList(), input.WebSecret,
    });

    private async Task DeleteAsync()
    {
        if (_widget is not { } widget)
        {
            return;
        }

        if (!await ConfirmDialog.AskAsync(Ui.WindowOf(this), "Widget löschen?", $"„{widget.Name}“ verschwindet aus der Leiste – auf allen Geräten der Cloud.", "Löschen", isDestructive: true))
        {
            return;
        }

        try
        {
            WidgetService.Delete(widget.Id);
            CancelTest();
            Closed?.Invoke(this, new FormResult($"Das Widget „{widget.Name}“ ist gelöscht.", null));
        }
        catch (BusinessException exception)
        {
            _message.Show(exception.Message, InfoSeverity.Error);
        }
    }
}

/// <summary>What a form tells its list when it closes: a message, and the row to select (or none).</summary>
public sealed record FormResult(string Message, Guid? Select);
