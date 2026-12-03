using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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
/// The create/update page of a widget: tabs Allgemein | Quelle | Darstellung | Aktionen, under them the live preview (the widget on a Windows task
/// bar and in a macOS menu bar, as it is being made) with "Jetzt testen". Only the fields of the chosen source show; a script that came from
/// another device can be allowed here. Buttons Speichern, Jetzt testen, Zurück … Löschen. The business layer checks everything; an error shows
/// at its field (on its tab).
/// </summary>
public sealed class WidgetForm : UserControl
{
    private static readonly WidgetSource[] Sources = Enum.GetValues<WidgetSource>();
    private static readonly string[] DecimalChoices = ["Automatisch", "0", "1", "2", "3"];

    private readonly TextBlock _title = new();
    private readonly TextBlock _subtitle = new();
    private readonly InfoBar _message = new();
    private readonly TabControl _tabs = new();

    // Allgemein
    private readonly TextBox _name = FormFields.TextBox("z. B. CPU-Temperatur");
    private readonly TextBox _description = FormFields.TextBox("Was das Widget zeigt (die zweite Zeile in Listen und im Fenster)");
    private readonly CheckBox _enabled = FormFields.Check("Aktiv – auf allen Geräten lesen und zeigen");
    private readonly ComboBox _platforms = new() { ItemsSource = Enum.GetValues<WidgetPlatforms>().Select(Texts.PlatformName).ToList(), MinWidth = 260 };

    // Quelle
    private readonly ComboBox _source = new() { ItemsSource = Sources.Select(Texts.SourceName).ToList(), MinWidth = 260 };
    private readonly NumericUpDown _interval = new() { Minimum = WidgetService.MinIntervalSeconds, Maximum = WidgetService.MaxIntervalSeconds, Increment = 5, FormatString = "0", MinWidth = 160 };
    private readonly ComboBox _metric = new() { ItemsSource = Enum.GetValues<SystemMetric>().Select(Texts.MetricName).ToList(), MinWidth = 300 };
    private readonly TextBox _target = FormFields.TextBox();
    private readonly MatFormField _targetField;
    private readonly ComboBox _haConnection = new() { MinWidth = 300 };
    private readonly ComboBox _haMode = new() { ItemsSource = Enum.GetValues<HomeAssistantMode>().Select(Texts.HomeAssistantModeName).ToList(), MinWidth = 300 };
    private readonly TextBox _entities = new() { AcceptsReturn = true, MinHeight = 64, Watermark = "sensor.wohnzimmer_temperatur (eine Entität pro Zeile)", FontFamily = MatTheme.MonoFont() };
    private readonly TextBox _domain = FormFields.TextBox("light");
    private readonly TextBox _countedState = FormFields.TextBox("on");
    private readonly TextBox _attribute = FormFields.TextBox("leer: der Zustand");
    private readonly MatFormField _entitiesField;
    private readonly MatFormField _domainField;
    private readonly MatFormField _countedStateField;
    private readonly MatFormField _attributeField;
    private readonly ComboBox _unifiConnection = new() { MinWidth = 300 };
    private readonly ComboBox _unifiMetric = new() { ItemsSource = Enum.GetValues<UniFiMetric>().Select(Texts.UniFiMetricName).ToList(), MinWidth = 300 };
    private readonly ComboBox _webConnection = new() { MinWidth = 300 };
    private readonly TextBox _webUrl = FormFields.TextBox("https://api.example.com/status");
    private readonly TextBox _jsonPath = FormFields.TextBox("data.temperature – leer: die Antwort als Text", mono: true);
    private readonly TextBox _secondJsonPath = FormFields.TextBox("optional, z. B. data.upload", mono: true);
    private readonly TextBox _headerName = FormFields.TextBox("z. B. Authorization");
    private readonly TextBox _headerValue = new() { PasswordChar = '●', Watermark = "Bleibt auf diesem Computer" };
    private readonly MatFormField _headerNameField;
    private readonly MatFormField _headerValueField;
    private readonly ComboBox _shell = new() { ItemsSource = Enum.GetValues<ScriptShell>().Select(Texts.ShellName).ToList(), MinWidth = 300 };
    private readonly TextBox _script = new() { AcceptsReturn = true, AcceptsTab = true, MinHeight = 180, MaxHeight = 360, TextWrapping = TextWrapping.NoWrap, FontFamily = MatTheme.MonoFont() };
    private readonly NumericUpDown _scriptTimeout = new() { Minimum = 1, Maximum = 600, Increment = 5, FormatString = "0", MinWidth = 160 };
    private readonly Button _trust = PageLayout.Button("shield", "Skript erlauben");
    private readonly TextBox _pingHost = FormFields.TextBox("1.1.1.1 oder server.local");
    private readonly TextBox _clockFormat = FormFields.TextBox("HH:mm");
    private readonly TextBox _timeZone = FormFields.TextBox("Europe/Berlin – leer: die Zeit dieses Computers");
    private readonly Dictionary<WidgetSource, Control> _sourcePanels = [];

    // Darstellung
    private readonly IconChoice _icon = new();
    private readonly CheckBox _showIcon = FormFields.Check("Symbol zeigen");
    private readonly TextBox _label = FormFields.TextBox("z. B. CPU");
    private readonly TextBox _format = FormFields.TextBox("leer: passend zur Quelle", mono: true);
    private readonly CheckBox _showUnit = FormFields.Check("Einheit zeigen (%, °C, Mbit/s)");
    private readonly ComboBox _decimals = new() { ItemsSource = DecimalChoices, MinWidth = 160 };
    private readonly ColorChoice _iconColor = new("Farbe des Symbols");
    private readonly ColorChoice _valueColor = new("Farbe des Werts");
    private readonly ColorChoice _secondColor = new("Farbe des zweiten Werts");
    private readonly TextBox _warning = FormFields.TextBox("z. B. 75");
    private readonly TextBox _critical = FormFields.TextBox("z. B. 90");
    private readonly CheckBox _lowIsBad = FormFields.Check("Niedrig ist schlecht (Akku, freier Platz)");
    private readonly CheckBox _sparkline = FormFields.Check("Kleine Kurve der letzten Werte in der Leiste");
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
    private Widget? _widget;
    private SourceValue? _lastValue;
    private string _lastValueKey = "";
    private WidgetReading? _lastReading;
    private bool _loading;
    private CancellationTokenSource? _test;

    public WidgetForm()
    {
        this.Use(BackgroundProperty, "Mat.Surface");
        AutomationProperties.SetName(_name, "Name des Widgets");
        AutomationProperties.SetName(_source, "Quelle");
        AutomationProperties.SetName(_script, "Skript");
        _targetField = FormFields.Field("Laufwerk", _target, "Target");
        _entitiesField = FormFields.Field("Entitäten", _entities, "Entities", "Wie in Home Assistant unter Einstellungen › Entitäten (z. B. light.kueche).");
        _domainField = FormFields.Field("Bereich", _domain, "Domain", "light, switch, binary_sensor, media_player …");
        _countedStateField = FormFields.Field("Gezählter Zustand", _countedState, "CountedState");
        _attributeField = FormFields.Field("Attribut", _attribute, "Attribute", "Optional: ein Attribut statt des Zustands (z. B. temperature eines Thermostats).");
        _headerNameField = FormFields.Field("Header für den Schlüssel", _headerName, "HeaderName", "Optional. Der Wert bleibt auf diesem Computer (nie in der Cloud).");
        _headerValueField = FormFields.Field("Wert des Headers", _headerValue, "WebSecret");

        var general = FormFields.Column(
            FormFields.Field("Name", _name, nameof(WidgetInput.Name)),
            FormFields.Field("Beschreibung", _description, nameof(WidgetInput.Description)),
            FormFields.Field("Systeme", _platforms, "Platforms", "Auf welchen Computern es läuft – ein PowerShell-Skript zum Beispiel nur unter Windows."),
            _enabled);

        _sourcePanels[WidgetSource.System] = FormFields.Column(FormFields.Field("Messwert", _metric, "Metric"), _targetField);
        _sourcePanels[WidgetSource.HomeAssistant] = FormFields.Column(
            ConnectionRow(_haConnection, ConnectionKind.HomeAssistant),
            FormFields.Field("Art", _haMode, "HaMode"), _entitiesField, _domainField, _countedStateField, _attributeField);
        _sourcePanels[WidgetSource.UniFi] = FormFields.Column(ConnectionRow(_unifiConnection, ConnectionKind.UniFi), FormFields.Field("Messwert", _unifiMetric, "UniFiMetric"));
        _sourcePanels[WidgetSource.Web] = FormFields.Column(
            ConnectionRow(_webConnection, ConnectionKind.Web, optional: true),
            FormFields.Field("Adresse", _webUrl, "WebUrl", "Mit Datenquelle genügt der Pfad (/api/status)."),
            FormFields.Field("JSON-Pfad", _jsonPath, "JsonPath", "Namen mit Punkt, Index in Klammern: data.sensors[0].value – leer: die erste Zeile der Antwort."),
            FormFields.Field("Zweiter JSON-Pfad", _secondJsonPath, "SecondJsonPath"),
            _headerNameField, _headerValueField);
        _trust.Click += (_, _) => Trust();
        _sourcePanels[WidgetSource.Script] = FormFields.Column(
            FormFields.Field("Shell", _shell, "Shell"),
            FormFields.Field("Skript", _script, "Script",
                "Die Ausgabe wird zum Widget: eine Zeile Text (eine Zahl darin ist der Wert) – oder JSON mit text, value, value2, unit, status (ok | warning | critical), icon, color, tooltip, details."),
            FormFields.Field("Längste Laufzeit (Sekunden)", _scriptTimeout, "ScriptTimeout"),
            _trust);
        _sourcePanels[WidgetSource.Ping] = FormFields.Column(FormFields.Field("Rechner", _pingHost, "PingHost"));
        _sourcePanels[WidgetSource.Clock] = FormFields.Column(
            FormFields.Field("Format", _clockFormat, "ClockFormat", "HH:mm · HH:mm:ss · ddd dd.MM. HH:mm"),
            FormFields.Field("Zeitzone", _timeZone, "TimeZone"));
        var sourcePanel = new StackPanel();
        sourcePanel.Children.Add(FormFields.Column(
            FormFields.Field("Quelle", _source, nameof(WidgetInput.Source)),
            FormFields.Field("Aktualisieren alle … Sekunden", _interval, nameof(WidgetInput.IntervalSeconds))));
        foreach (var panel in _sourcePanels.Values)
        {
            panel.Margin = new Thickness(0);
            sourcePanel.Children.Add(panel);
        }

        var colors = new WrapPanel { Children = { Labelled("Symbol", _iconColor), Labelled("Wert", _valueColor), Labelled("Zweiter Wert", _secondColor) } };
        var thresholds = new WrapPanel { Children = { Labelled("Gelb ab", _warning), Labelled("Rot ab", _critical) } };
        var look = FormFields.Column(
            FormFields.Field("Symbol", _icon, "Icon"),
            _showIcon,
            FormFields.Field("Beschriftung", _label, "Label", "Ein Wort vor dem Wert."),
            FormFields.Field("Format", _format, "Format", WidgetFormat.Placeholders),
            _showUnit,
            FormFields.Field("Nachkommastellen", _decimals, "Decimals"),
            FormFields.Field("Farben", colors, "Colors", "Über einer Schwelle wird der Wert gelb oder rot – egal welche Farbe er sonst hat."),
            FormFields.Field("Schwellen", thresholds, "Thresholds"),
            _lowIsBad,
            _sparkline,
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
            PageLayout.Tab("Quelle", sourcePanel),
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
                Closed?.Invoke(this, new FormResult($"Das Widget „{widget.Name}“ ist gespeichert.", widget.Id));
            }
        };
        _testButton.Click += async (_, _) => await TestAsync();
        var back = PageLayout.Back();
        back.Click += (_, _) => Closed?.Invoke(this, null);
        _deleteButton.Click += async (_, _) => await DeleteAsync();
        Content = PageLayout.Form(PageLayout.Header(_title, _subtitle), _message, body, new ActionBar { Children = { _saveButton, _testButton, back, _deleteButton } });

        _source.SelectionChanged += (_, _) => OnSourceChanged();
        _metric.SelectionChanged += (_, _) => OnSourceChanged();
        _haMode.SelectionChanged += (_, _) => ApplyVisibility();
        _webConnection.SelectionChanged += (_, _) => ApplyVisibility();
        _headerName.TextChanged += (_, _) => ApplyVisibility();
        foreach (var box in new[] { _name, _label, _format, _warning, _critical, _target, _entities, _domain, _countedState, _attribute, _webUrl, _jsonPath, _secondJsonPath, _pingHost, _clockFormat, _timeZone })
        {
            box.TextChanged += (_, _) => SchedulePreview();
        }

        foreach (var box in new ComboBox[] { _decimals, _iconColor, _valueColor, _secondColor, _icon, _haConnection, _unifiConnection, _unifiMetric, _shell, _platforms })
        {
            box.SelectionChanged += (_, _) => SchedulePreview();
        }

        foreach (var check in new[] { _showIcon, _showUnit, _lowIsBad, _sparkline, _compact, _enabled })
        {
            check.IsCheckedChanged += (_, _) => SchedulePreview();
        }

        _click.Changed += (_, _) => SchedulePreview();
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            UpdatePreview();
        };
    }

    /// <summary>The form was left: what to tell on the list (and which widget to select), or null ("Zurück").</summary>
    public event EventHandler<FormResult?>? Closed;

    public TabControl Tabs => _tabs;

    public InfoBar Message => _message;

    public TextBox NameBox => _name;

    public ComboBox SourceBox => _source;

    public ComboBox MetricBox => _metric;

    public TextBox ScriptBox => _script;

    public TextBox FormatBox => _format;

    public TextBox LabelBox => _label;

    public ComboBox ConnectionBox => _haConnection;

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
        _loading = true;
        _widget = widget;
        _templateId = input.TemplateId;
        _lastValue = null;
        _lastReading = widget is null ? null : WidgetEngine.ReadingOf(widget.Id);
        _message.Hide();
        FormErrors.ShowError(this, null, "");
        LoadConnections();

        _name.Text = input.Name;
        _description.Text = input.Description;
        _enabled.IsChecked = input.IsEnabled;
        _platforms.SelectedIndex = (int)input.Platforms;
        _source.SelectedIndex = Array.IndexOf(Sources, input.Source);
        _interval.Value = input.IntervalSeconds;
        _metric.SelectedIndex = (int)input.System.Metric;
        _target.Text = input.System.Target;
        SelectConnection(_haConnection, input.HomeAssistant.ConnectionId);
        _haMode.SelectedIndex = (int)input.HomeAssistant.Mode;
        _entities.Text = string.Join(Environment.NewLine, input.HomeAssistant.Entities);
        _domain.Text = input.HomeAssistant.Domain;
        _countedState.Text = input.HomeAssistant.CountedState;
        _attribute.Text = input.HomeAssistant.Attribute;
        SelectConnection(_unifiConnection, input.UniFi.ConnectionId);
        _unifiMetric.SelectedIndex = (int)input.UniFi.Metric;
        SelectConnection(_webConnection, input.Web.ConnectionId);
        _webUrl.Text = input.Web.Url;
        _jsonPath.Text = input.Web.JsonPath;
        _secondJsonPath.Text = input.Web.SecondJsonPath;
        _headerName.Text = input.Web.HeaderName;
        _headerValue.Text = input.WebSecret;
        _shell.SelectedIndex = (int)input.Script.Shell;
        _script.Text = input.Script.Code;
        _scriptTimeout.Value = input.Script.TimeoutSeconds;
        _pingHost.Text = input.Ping.Host;
        _clockFormat.Text = input.Clock.Format;
        _timeZone.Text = input.Clock.TimeZone;

        var look = input.Look;
        _icon.Icon = look.Icon;
        _showIcon.IsChecked = look.ShowIcon;
        _label.Text = look.Label;
        _format.Text = look.Format;
        _showUnit.IsChecked = look.ShowUnit;
        _decimals.SelectedIndex = look.Decimals + 1;
        _iconColor.Color = look.IconColor;
        _valueColor.Color = look.ValueColor;
        _secondColor.Color = look.SecondColor;
        _warning.Text = Number(look.WarningAbove);
        _critical.Text = Number(look.CriticalAbove);
        _lowIsBad.IsChecked = look.LowIsBad;
        _sparkline.IsChecked = look.ShowSparkline;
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
            ? $"Wert aus der Leiste, gelesen {Texts.Ago(shown.Time)} – „Jetzt testen“ liest die Quelle neu."
            : "„Jetzt testen“ liest die Quelle einmal und zeigt hier den Wert.";
        ApplyVisibility();
        UpdatePreview();
        if (input.Source is WidgetSource.System or WidgetSource.Clock || widget is not null && _lastReading is null && input.Source != WidgetSource.Script)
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
        Source = SelectedSource,
        TemplateId = _widget?.TemplateId ?? _templateId,
        IntervalSeconds = (int)(_interval.Value ?? 30),
        System = new SystemSourceOptions { Metric = (SystemMetric)Math.Max(0, _metric.SelectedIndex), Target = _target.Text ?? "" },
        HomeAssistant = new HomeAssistantSourceOptions
        {
            ConnectionId = ConnectionOf(_haConnection),
            Mode = (HomeAssistantMode)Math.Max(0, _haMode.SelectedIndex),
            Entities = (_entities.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            Domain = _domain.Text ?? "",
            CountedState = _countedState.Text ?? "",
            Attribute = _attribute.Text ?? "",
        },
        UniFi = new UniFiSourceOptions { ConnectionId = ConnectionOf(_unifiConnection), Metric = (UniFiMetric)Math.Max(0, _unifiMetric.SelectedIndex) },
        Web = new WebSourceOptions
        {
            ConnectionId = ConnectionOf(_webConnection),
            Url = _webUrl.Text ?? "",
            JsonPath = _jsonPath.Text ?? "",
            SecondJsonPath = _secondJsonPath.Text ?? "",
            HeaderName = ConnectionOf(_webConnection) == Guid.Empty ? _headerName.Text ?? "" : "",
        },
        WebSecret = ConnectionOf(_webConnection) == Guid.Empty ? _headerValue.Text ?? "" : "",
        Script = new ScriptSourceOptions { Shell = (ScriptShell)Math.Max(0, _shell.SelectedIndex), Code = _script.Text ?? "", TimeoutSeconds = (int)(_scriptTimeout.Value ?? 20) },
        Ping = new PingSourceOptions { Host = _pingHost.Text ?? "" },
        Clock = new ClockSourceOptions { Format = _clockFormat.Text ?? "", TimeZone = _timeZone.Text ?? "" },
        Look = new WidgetLook
        {
            Icon = _icon.Icon,
            ShowIcon = _showIcon.IsChecked == true,
            Label = _label.Text ?? "",
            Format = _format.Text ?? "",
            ShowUnit = _showUnit.IsChecked == true,
            Decimals = Math.Max(0, _decimals.SelectedIndex) - 1,
            IconColor = _iconColor.Color,
            ValueColor = _valueColor.Color,
            SecondColor = _secondColor.Color,
            WarningAbove = ParseThreshold(_warning.Text),
            CriticalAbove = ParseThreshold(_critical.Text),
            LowIsBad = _lowIsBad.IsChecked == true,
            ShowSparkline = _sparkline.IsChecked == true,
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
            CheckThresholds();
            var input = Read();
            var widget = _widget is null ? WidgetService.Create(input) : WidgetService.Update(_widget.Id, input);
            _widget = widget;
            _title.Text = widget.Name;
            _deleteButton.IsVisible = true;
            return widget;
        }
        catch (BusinessException exception)
        {
            PageLayout.ShowError(this, _tabs, _message, exception);
            return null;
        }
    }

    /// <summary>The template a new widget comes from (kept when the form is saved).</summary>
    private string _templateId = "";

    internal void SetTemplate(string templateId) => _templateId = templateId;

    /// <summary>"Jetzt testen": reads the source as the form has it and shows the value in the preview.</summary>
    public async Task TestAsync()
    {
        _test?.Cancel();
        var test = _test = new CancellationTokenSource();
        FormErrors.ShowError(this, null, "");
        _previewState.Text = "Wird gelesen …";
        try
        {
            CheckThresholds();
            var input = Read();
            var (reading, value) = await WidgetEngine.TestAsync(input, _widget?.Id, test.Token);
            if (test.IsCancellationRequested)
            {
                return;
            }

            _lastValue = value;
            _lastValueKey = SourceKey(input);
            _lastReading = reading;
            ShowPreview(WidgetService.Preview(input, _widget?.Id), reading);
            _previewState.Text = reading.Status == WidgetStatus.Error
                ? $"Die Quelle antwortet nicht: {reading.Error}"
                : $"Gelesen um {reading.Time.ToLocalTime():HH:mm:ss} · {reading.Text}";
        }
        catch (BusinessException exception)
        {
            _previewState.Text = exception.Message;
            PageLayout.ShowError(this, _tabs, _message, exception);
        }
        catch (OperationCanceledException)
        {
            // a newer test runs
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

    /// <summary>The preview with the look as it is now: the last answer of the source made again with the new look (no source asked).</summary>
    private void UpdatePreview()
    {
        WidgetInput input;
        Widget preview;
        try
        {
            input = Read() with { Name = (_name.Text ?? "").Trim().Length > 0 ? _name.Text! : "Widget" };
            preview = WidgetService.Preview(input, _widget?.Id);
        }
        catch (BusinessException)
        {
            return;
        }

        var reading = _lastValue is { } value && _lastValueKey == SourceKey(input) ? WidgetFormat.Compose(preview, value, AppClock.UtcNow)
            : _lastReading is { } last && _lastValueKey.Length == 0 ? last
            : new WidgetReading { WidgetId = preview.Id, Segments = [new ReadingSegment(preview.Look.Label.Length > 0 ? preview.Look.Label : "Jetzt testen", WidgetColor.Muted)] };
        ShowPreview(preview, reading);
    }

    private void ShowPreview(Widget widget, WidgetReading reading)
    {
        var history = _widget is not null ? WidgetEngine.HistoryOf(_widget.Id) : [];
        _preview.Show([widget], _ => reading, _ => history);
    }

    private void OnSourceChanged()
    {
        ApplyVisibility();
        if (_loading)
        {
            return;
        }

        _lastValue = null;
        _lastReading = null;
        _lastValueKey = "";
        if (SelectedSource is WidgetSource.System or WidgetSource.Clock)
        {
            _ = TestAsync();
        }
        else
        {
            SchedulePreview();
        }
    }

    /// <summary>Only the fields of the chosen source (and within it: of the chosen kind) show.</summary>
    private void ApplyVisibility()
    {
        var source = SelectedSource;
        foreach (var (kind, panel) in _sourcePanels)
        {
            panel.IsVisible = kind == source;
        }

        var metric = (SystemMetric)Math.Max(0, _metric.SelectedIndex);
        _targetField.IsVisible = metric is SystemMetric.Disk or SystemMetric.Network;
        (_targetField.Label, _target.Watermark) = metric == SystemMetric.Network
            ? ("Netzwerkadapter", "leer: alle Adapter zusammen (z. B. Ethernet, WLAN)")
            : ("Laufwerk", OperatingSystem.IsWindows() ? @"leer: das Systemlaufwerk (z. B. D:\)" : "leer: die Startfestplatte (z. B. /Volumes/Daten)");
        var mode = (HomeAssistantMode)Math.Max(0, _haMode.SelectedIndex);
        _entitiesField.IsVisible = mode != HomeAssistantMode.Count;
        _domainField.IsVisible = _countedStateField.IsVisible = mode == HomeAssistantMode.Count;
        _attributeField.IsVisible = mode == HomeAssistantMode.State;
        var ownAddress = ConnectionOf(_webConnection) == Guid.Empty;
        _headerNameField.IsVisible = ownAddress;
        _headerValueField.IsVisible = ownAddress && (_headerName.Text ?? "").Trim().Length > 0;
        var untrusted = _widget is { } widget && ScriptTrust.CodeOf(widget).Count > 0 && !ScriptTrust.IsTrusted(widget);
        _trust.IsVisible = untrusted && source == WidgetSource.Script && !AccessPolicy.AreScriptsDisabled;
        _secondColor.IsEnabled = source is WidgetSource.System or WidgetSource.UniFi or WidgetSource.Web or WidgetSource.Script;
        SchedulePreview();
    }

    private WidgetSource SelectedSource => Sources[Math.Max(0, _source.SelectedIndex)];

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
            _message.Show("Das Skript läuft jetzt auch auf diesem Computer.", InfoSeverity.Success);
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

    /// <summary>The data sources of each kind, in the choices of the source panels (the web choice also offers "none").</summary>
    private void LoadConnections()
    {
        _haConnection.ItemsSource = ConnectionService.OfKind(ConnectionKind.HomeAssistant).Select(connection => new ConnectionChoice(connection.Id, connection.Name)).ToList();
        _unifiConnection.ItemsSource = ConnectionService.OfKind(ConnectionKind.UniFi).Select(connection => new ConnectionChoice(connection.Id, connection.Name)).ToList();
        _webConnection.ItemsSource = new[] { new ConnectionChoice(Guid.Empty, "Keine – eigene Adresse") }
            .Concat(ConnectionService.OfKind(ConnectionKind.Web).Select(connection => new ConnectionChoice(connection.Id, connection.Name))).ToList();
    }

    private static void SelectConnection(ComboBox box, Guid id)
    {
        var choices = box.ItemsSource?.Cast<ConnectionChoice>().ToList() ?? [];
        box.SelectedItem = choices.FirstOrDefault(choice => choice.Id == id) ?? (id == Guid.Empty ? choices.FirstOrDefault(choice => choice.Id == Guid.Empty) : null);
    }

    private static Guid ConnectionOf(ComboBox box) => box.SelectedItem is ConnectionChoice choice ? choice.Id : Guid.Empty;

    private Control ConnectionRow(ComboBox box, ConnectionKind kind, bool optional = false)
    {
        AutomationProperties.SetName(box, $"Datenquelle {Texts.ConnectionKindName(kind)}");
        var add = PageLayout.Button("plus", "Neue Datenquelle …");
        add.Click += async (_, _) =>
        {
            if (await ConfirmDialog.AskAsync(Ui.WindowOf(this), "Neue Datenquelle anlegen?",
                    "Das Widget ist noch nicht gespeichert. Speichere es zuerst – oder lege die Datenquelle jetzt an und komm danach hierher zurück.", "Datenquelle anlegen")
                && Ui.WindowOf(this) is MainWindow window)
            {
                window.ShowNewConnection(kind);
            }
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto"), ColumnSpacing = 8 };
        row.Children.Add(box);
        Grid.SetColumn(add, 1);
        row.Children.Add(add);
        return FormFields.Field("Datenquelle", row, "Connection", optional ? "Optional: Adresse, Header und Schlüssel kommen dann von ihr." : null);
    }

    private static Control Labelled(string label, Control control) => new StackPanel
    {
        Spacing = 4,
        Margin = new Thickness(0, 0, 14, 6),
        Children = { new TextBlock { Text = label, FontSize = MatTokens.Type.FsSm }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted"), control },
    };

    /// <summary>What the source depends on (the preview may reuse the last answer as long as this stays).</summary>
    private static string SourceKey(WidgetInput input) => System.Text.Json.JsonSerializer.Serialize(new object[]
    {
        input.Source, input.System, input.HomeAssistant, input.UniFi, input.Web, input.Script, input.Ping, input.Clock,
    });

    private void CheckThresholds()
    {
        foreach (var box in new[] { _warning, _critical })
        {
            if ((box.Text ?? "").Trim().Length > 0 && ParseThreshold(box.Text) is null)
            {
                throw new BusinessException("Eine Schwelle ist eine Zahl (z. B. 75 oder 1,5).", "Thresholds");
            }
        }
    }

    private static double? ParseThreshold(string? text) =>
        (text ?? "").Trim() is { Length: > 0 } value && double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static string Number(double? value) => value is { } number ? number.ToString("0.##", WidgetFormat.German) : "";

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
            Closed?.Invoke(this, new FormResult($"Das Widget „{widget.Name}“ ist gelöscht.", null));
        }
        catch (BusinessException exception)
        {
            _message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    /// <summary>A data source in a choice.</summary>
    private sealed record ConnectionChoice(Guid Id, string Name)
    {
        public override string ToString() => Name;
    }
}

/// <summary>What a form tells its list when it closes: a message, and the row to select (or none).</summary>
public sealed record FormResult(string Message, Guid? Select);
