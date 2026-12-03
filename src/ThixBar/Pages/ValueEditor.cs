using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Pages;

/// <summary>
/// One value of a widget in its form – ONE code base for every value (a widget has up to eight, several cards on one page): a card that folds,
/// its head with the number, the name and where the value comes from (up, down, remove), inside the source (this computer, Home Assistant with
/// the entities and rooms of the data source to choose, UniFi, web, script, ping, clock – only the fields of the chosen source and kind) and how
/// the value reads (name in the bar, icon, colour, format, unit, decimals, scale, thresholds, the width it keeps, in the bar or only in the
/// window). The errors of the business layer show at its fields ("Value2.Entities").
/// </summary>
internal sealed class ValueEditor : Border
{
    private static readonly WidgetSource[] Sources = Enum.GetValues<WidgetSource>();
    private static readonly string[] DecimalChoices = ["Automatisch", "0", "1", "2", "3", "4"];
    private static readonly Dictionary<Guid, IReadOnlyList<EntityChoice>> EntityCache = [];
    private static readonly Dictionary<Guid, IReadOnlyList<string>> AreaCache = [];
    private static (IReadOnlyList<string> Drives, DateTime When)? _drives;

    private readonly List<(MatFormField Field, string Name)> _fields = [];
    private readonly TextBlock _number = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _summary = new() { FontSize = MatTokens.Type.FsSm, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly MatIcon _chevron = new() { Icon = "chevron-down", Size = 16, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _up = IconButton("chevron-up", "Nach oben");
    private readonly Button _down = IconButton("chevron-down", "Nach unten");
    private readonly Button _remove = IconButton("trash", "Wert entfernen");
    private readonly StackPanel _body = new() { Spacing = 0, Margin = new Thickness(0, 6, 0, 0) };

    // Quelle
    private readonly TextBox _label = FormFields.TextBox("z. B. Download, Wohnzimmer, C:");
    private readonly ComboBox _source = new() { ItemsSource = Sources.Select(Texts.SourceName).ToList(), MinWidth = 260 };
    private readonly ComboBox _metric = new() { ItemsSource = Enum.GetValues<SystemMetric>().Select(Texts.MetricName).ToList(), MinWidth = 300 };
    private readonly ComboBox _drive = new() { MinWidth = 300 };
    private readonly TextBox _adapter = FormFields.TextBox("leer: alle Adapter zusammen (z. B. Ethernet, WLAN)");
    private readonly ComboBox _haConnection = new() { MinWidth = 300 };
    private readonly ComboBox _haMode = new() { ItemsSource = Enum.GetValues<HomeAssistantMode>().Select(Texts.HomeAssistantModeName).ToList(), MinWidth = 300 };
    private readonly AutoCompleteBox _entity = new() { MinWidth = 300, FilterMode = AutoCompleteFilterMode.Custom, MinimumPrefixLength = 0, MaxDropDownHeight = 320 };
    private readonly TextBox _entities = new() { AcceptsReturn = true, MinHeight = 64, Watermark = "sensor.steckdose_buero_leistung (eine Entität pro Zeile)", FontFamily = MatTheme.MonoFont() };
    private readonly TextBox _domain = FormFields.TextBox("light");
    private readonly TextBox _countedState = FormFields.TextBox("on");
    private readonly TextBox _attribute = FormFields.TextBox("leer: der Zustand (z. B. current_temperature)");
    private readonly AutoCompleteBox _area = new() { MinWidth = 300, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0, Watermark = "Wohnzimmer" };
    private readonly TextBlock _entityState = new() { FontSize = MatTokens.Type.FsSm, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _energyHint = new()
    {
        Text = "Nichts einzustellen: ThixBar übernimmt, was im Energie-Dashboard von Home Assistant eingetragen ist – Netz, Solar, Akku, Haus, Gas, "
               + "Wasser und Geräte; die Leistung jetzt aus seinen Leistungssensoren, die Energie von heute aus seiner Statistik. Als Darstellung passt „Energiefluss“.",
        FontSize = MatTokens.Type.FsSm,
        TextWrapping = TextWrapping.Wrap,
        IsVisible = false,
    };
    private readonly ComboBox _unifiConnection = new() { MinWidth = 300 };
    private readonly ComboBox _unifiMetric = new() { ItemsSource = Enum.GetValues<UniFiMetric>().Select(Texts.UniFiMetricName).ToList(), MinWidth = 300 };
    private readonly ComboBox _webConnection = new() { MinWidth = 300 };
    private readonly TextBox _webUrl = FormFields.TextBox("https://api.example.com/status");
    private readonly TextBox _jsonPath = FormFields.TextBox("data.temperature – leer: die Antwort als Text", mono: true);
    private readonly TextBox _headerName = FormFields.TextBox("z. B. Authorization");
    private readonly ComboBox _shell = new() { ItemsSource = Enum.GetValues<ScriptShell>().Select(Texts.ShellName).ToList(), MinWidth = 300 };
    private readonly TextBox _script = new() { AcceptsReturn = true, AcceptsTab = true, MinHeight = 160, MaxHeight = 340, TextWrapping = TextWrapping.NoWrap, FontFamily = MatTheme.MonoFont() };
    private readonly NumericUpDown _scriptTimeout = new() { Minimum = 1, Maximum = 600, Increment = 5, FormatString = "0", MinWidth = 160 };
    private readonly TextBox _pingHost = FormFields.TextBox("1.1.1.1 oder server.local");
    private readonly TextBox _clockFormat = FormFields.TextBox("HH:mm");
    private readonly TextBox _timeZone = FormFields.TextBox("Europe/Berlin – leer: die Zeit dieses Computers");
    private readonly Dictionary<WidgetSource, Control> _sourcePanels = [];
    private readonly MatFormField _driveField;
    private readonly MatFormField _adapterField;
    private readonly MatFormField _entityField;
    private readonly MatFormField _entitiesField;
    private readonly MatFormField _domainField;
    private readonly MatFormField _countedStateField;
    private readonly MatFormField _attributeField;
    private readonly MatFormField _areaField;
    private readonly MatFormField _headerNameField;

    // Aussehen
    private readonly IconChoice _icon = new();
    private readonly CheckBox _showLabel = FormFields.Check("Namen in der Leiste zeigen (z. B. „C: 63 %“)");
    private readonly ColorChoice _color = new("Farbe des Werts");
    private readonly TextBox _format = FormFields.TextBox("leer: passend zur Quelle", mono: true);
    private readonly TextBox _unit = FormFields.TextBox("leer: die der Quelle");
    private readonly CheckBox _showUnit = FormFields.Check("Einheit zeigen");
    private readonly ComboBox _decimals = new() { ItemsSource = DecimalChoices, MinWidth = 140 };
    private readonly TextBox _min = FormFields.TextBox("0");
    private readonly TextBox _max = FormFields.TextBox("automatisch");
    private readonly TextBox _warning = FormFields.TextBox("z. B. 75");
    private readonly TextBox _critical = FormFields.TextBox("z. B. 90");
    private readonly CheckBox _lowIsBad = FormFields.Check("Niedrig ist schlecht (Akku, freier Platz)");
    private readonly NumericUpDown _minWidth = new() { Minimum = 0, Maximum = 20, Increment = 1, FormatString = "0", MinWidth = 130 };
    private readonly CheckBox _showInBar = FormFields.Check("In der Leiste zeigen (sonst nur im Fenster)");

    private int _index;
    private bool _loading;
    private bool _expanded = true;
    private WidgetValue _loaded = new();
    private string _sourceKey = "";
    private string _lookKey = "";

    public ValueEditor(int index)
    {
        Padding = new Thickness(14, 10);
        CornerRadius = new CornerRadius(10);
        BorderThickness = new Thickness(1);
        Margin = new Thickness(0, 0, 0, 10);
        this.Use(BorderBrushProperty, "Mat.Border").Use(BackgroundProperty, "Mat.Surface2");
        _summary.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        _entityState.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        _energyHint.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        _chevron.Use(MatIcon.ForegroundProperty, "Mat.TextMuted");
        AutomationProperties.SetName(_source, "Quelle");
        AutomationProperties.SetName(_script, "Skript");
        AutomationProperties.SetName(_label, "Name des Werts");
        AutomationProperties.SetName(_entity, "Entität");
        AutomationProperties.SetName(_area, "Raum");
        AutomationProperties.SetName(_minWidth, "Mindestbreite");
        _entity.ItemFilter = (search, item) => item is EntityChoice choice && (search is null || search.Length == 0
            || choice.EntityId.Contains(search, StringComparison.OrdinalIgnoreCase) || choice.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase));
        _entity.ItemSelector = (_, item) => item is EntityChoice choice ? choice.EntityId : "";
        _entity.Watermark = "Name oder ID tippen – z. B. light.kueche";
        _entity.FontFamily = MatTheme.MonoFont();

        // the head: number, name and source, the buttons; a click folds the card
        var titles = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { _number, _summary } };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), ColumnSpacing = 8, Background = null };
        head.Children.Add(_chevron);
        Grid.SetColumn(titles, 1);
        head.Children.Add(titles);
        foreach (var (button, column) in new[] { (_up, 2), (_down, 3), (_remove, 4) })
        {
            Grid.SetColumn(button, column);
            head.Children.Add(button);
        }

        head.PointerPressed += (_, e) =>
        {
            if (e.Source is Visual source && !IsInButton(source))
            {
                IsExpanded = !IsExpanded;
            }
        };
        head.Cursor = new Cursor(StandardCursorType.Hand);
        _up.Click += (_, _) => MoveRequested?.Invoke(this, -1);
        _down.Click += (_, _) => MoveRequested?.Invoke(this, 1);
        _remove.Click += (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty);

        _driveField = Field("Laufwerk", _drive, "Target", "„Alle Laufwerke“ zeigt jedes Laufwerk des Computers, auf dem das Widget läuft, als eigenen Wert.");
        _adapterField = Field("Netzwerkadapter", _adapter, "Adapter");
        _entityField = Field("Entität", _entity, "Entities", "Wie in Home Assistant unter Einstellungen › Entitäten. Ein Licht lässt sich im Fenster schalten und dimmen, ein Thermostat einstellen.");
        _entitiesField = Field("Entitäten", _entities, "Entities");
        _domainField = Field("Bereich", _domain, "Domain", "light, switch, binary_sensor, media_player …");
        _countedStateField = Field("Gezählter Zustand", _countedState, "CountedState");
        _attributeField = Field("Attribut", _attribute, "Attribute", "Optional: ein Attribut statt des Zustands.");
        _areaField = Field("Raum", _area, "Area", "Ein Bereich von Home Assistant: in der Leiste Temperatur und Lichter, im Fenster alles darin zum Schalten.");
        _headerNameField = Field("Header für den Schlüssel", _headerName, "HeaderName", "Optional. Den Wert gibst du unter den Werten ein; er bleibt auf diesem Computer.");

        _sourcePanels[WidgetSource.System] = Column(Field("Messwert", _metric, "Metric"), _driveField, _adapterField);
        _sourcePanels[WidgetSource.HomeAssistant] = Column(
            ConnectionRow(_haConnection, ConnectionKind.HomeAssistant),
            Field("Art", _haMode, "HaMode"), _entityField, _entitiesField, _domainField, _countedStateField, _attributeField, _areaField, _energyHint, _entityState);
        _sourcePanels[WidgetSource.UniFi] = Column(ConnectionRow(_unifiConnection, ConnectionKind.UniFi), Field("Messwert", _unifiMetric, "UniFiMetric"));
        _sourcePanels[WidgetSource.Web] = Column(
            ConnectionRow(_webConnection, ConnectionKind.Web, optional: true),
            Field("Adresse", _webUrl, "WebUrl", "Mit Datenquelle genügt der Pfad (/api/status). Werte mit derselben Adresse fragen sie nur einmal ab."),
            Field("JSON-Pfad", _jsonPath, "JsonPath", "Namen mit Punkt, Index in Klammern: data.sensors[0].value – leer: die erste Zeile der Antwort."),
            _headerNameField);
        _sourcePanels[WidgetSource.Script] = Column(
            Field("Shell", _shell, "Shell"),
            Field("Skript", _script, "Script",
                "Die Ausgabe wird zum Wert: eine Zeile Text (eine Zahl darin ist der Wert) – oder JSON mit text, value, unit, status, icon, color (auch als Hex-Wert), tooltip, details; mehrere Werte als {\"values\": [{\"label\": …, \"value\": …}]}."),
            Field("Längste Laufzeit (Sekunden)", _scriptTimeout, "ScriptTimeout"));
        _sourcePanels[WidgetSource.Ping] = Column(Field("Rechner", _pingHost, "PingHost"));
        _sourcePanels[WidgetSource.Clock] = Column(
            Field("Format", _clockFormat, "ClockFormat", "HH:mm · HH:mm:ss · ddd dd.MM. HH:mm"),
            Field("Zeitzone", _timeZone, "TimeZone"));

        var sources = new StackPanel();
        foreach (var panel in _sourcePanels.Values)
        {
            sources.Children.Add(panel);
        }

        var scale = Row(Labelled("Anfang", _min), Labelled("Ende", _max));
        var thresholds = Row(Labelled("Gelb ab", _warning), Labelled("Rot ab", _critical));
        var lookRow = Row(Labelled("Farbe", _color), Labelled("Symbol", _icon), Labelled("Nachkommastellen", _decimals), Labelled("Mindestbreite (Zeichen)", _minWidth));
        ToolTip.SetTip(_minWidth, "0: automatisch – so breit wie der größte Wert der Skala, und nie schmaler, solange ThixBar läuft.");
        var look = Column(
            SectionTitle("Aussehen des Werts"),
            Field("Darstellung", lookRow, "Look", "Automatisch: die Farbe der Leiste im Text, eine eigene Farbe je Wert in Kurven, Balken und Ringen. Über einer Schwelle wird der Wert gelb oder rot."),
            _showLabel,
            Row(Labelled("Format", _format, 280), Labelled("Einheit", _unit, 120)),
            _showUnit,
            Field("Skala (Balken, Ring, Kurve)", scale, "Scale", "Leer: 0 bis zum größten Wert – Prozent von 0 bis 100."),
            Field("Schwellen", thresholds, "Thresholds"),
            _lowIsBad,
            _showInBar);
        ToolTip.SetTip(_format, WidgetFormat.Placeholders);

        _body.Children.Add(Column(Field("Name", _label, "Label", "Im Fenster, in der Legende – und in der Leiste, wenn gewünscht."), Field("Quelle", _source, "Source")));
        _body.Children.Add(sources);
        _body.Children.Add(look);
        Child = new StackPanel { Children = { head, _body } };

        _source.SelectionChanged += (_, _) => OnSourceChanged();
        _metric.SelectionChanged += (_, _) => OnSourceChanged();
        _haMode.SelectionChanged += (_, _) => OnSourceChanged();
        _haConnection.SelectionChanged += (_, _) => OnSourceChanged();
        _webConnection.SelectionChanged += (_, _) => OnSourceChanged();
        _headerName.TextChanged += (_, _) => OnSourceChanged();
        _entity.GotFocus += async (_, _) => await LoadEntitiesAsync();
        _area.GotFocus += async (_, _) => await LoadAreasAsync();
        _entity.TextChanged += (_, _) => OnSourceEdited();
        _area.TextChanged += (_, _) => OnSourceEdited();
        foreach (var box in new[] { _entities, _domain, _countedState, _attribute, _adapter, _webUrl, _jsonPath, _pingHost, _clockFormat, _timeZone, _script })
        {
            box.TextChanged += (_, _) => OnSourceEdited();
        }

        foreach (var box in new[] { _drive, _unifiConnection, _unifiMetric, _shell })
        {
            box.SelectionChanged += (_, _) => OnSourceEdited();
        }

        foreach (var box in new[] { _label, _format, _unit, _min, _max, _warning, _critical })
        {
            box.TextChanged += (_, _) => OnLookChanged();
        }

        foreach (var box in new ComboBox[] { _icon, _decimals })
        {
            box.SelectionChanged += (_, _) => OnLookChanged();
        }

        foreach (var check in new[] { _showLabel, _showUnit, _lowIsBad, _showInBar })
        {
            check.IsCheckedChanged += (_, _) => OnLookChanged();
        }

        _color.Changed += (_, _) => OnLookChanged();
        _minWidth.ValueChanged += (_, _) => OnLookChanged();
        _scriptTimeout.ValueChanged += (_, _) => OnSourceEdited();
        Index = index;
        Load(new WidgetValue());
    }

    /// <summary>How the value reads changed (the preview draws it again).</summary>
    public event EventHandler? Changed;

    /// <summary>Where the value comes from changed (the preview reads the sources again).</summary>
    public event EventHandler? SourceChanged;

    /// <summary>Up (-1) or down (+1).</summary>
    public event EventHandler<int>? MoveRequested;

    public event EventHandler? RemoveRequested;

    /// <summary>"Neue Datenquelle …": the form asks and opens the data source page.</summary>
    public event EventHandler<ConnectionKind>? NewConnectionRequested;

    /// <summary>The place of the value (0-based): its number in the head and the names of its fields ("Value1.Entities").</summary>
    public int Index
    {
        get => _index;
        set
        {
            _index = value;
            _number.Text = $"Wert {value + 1}";
            AutomationProperties.SetName(this, $"Wert {value + 1}");
            foreach (var (formField, name) in _fields)
            {
                FormErrors.SetField(formField, WidgetService.ValueField(value, name));
            }
        }
    }

    public bool IsExpanded
    {
        get => _expanded;
        set
        {
            _expanded = value;
            _body.IsVisible = value;
            _chevron.Icon = value ? "chevron-down" : "chevron-right";
        }
    }

    public ComboBox SourceBox => _source;

    public ComboBox MetricBox => _metric;

    public ComboBox DriveBox => _drive;

    public TextBox LabelBox => _label;

    public TextBox ScriptBox => _script;

    public TextBox FormatBox => _format;

    public AutoCompleteBox EntityBox => _entity;

    public AutoCompleteBox AreaBox => _area;

    public ComboBox ConnectionBox => _haConnection;

    public ComboBox ModeBox => _haMode;

    public ColorChoice ColorBox => _color;

    public NumericUpDown MinWidthBox => _minWidth;

    public Button UpButton => _up;

    public Button DownButton => _down;

    public Button RemoveButton => _remove;

    public WidgetSource Source => Sources[Math.Max(0, _source.SelectedIndex)];

    /// <summary>A web value without data source that sends a secret header (the form asks for its value once).</summary>
    public bool HasOwnHeader => Source == WidgetSource.Web && ConnectionOf(_webConnection) == Guid.Empty && (_headerName.Text ?? "").Trim().Length > 0;

    /// <summary>The value of the last reading in the head ("63 %"), or where it comes from.</summary>
    public void ShowReading(ValueReading? reading)
    {
        var line = Texts.ValueLine(SafeRead());
        _summary.Text = reading is null ? line : $"{line} · {(reading.Status == WidgetStatus.Error ? reading.Error : reading.Text)}";
    }

    public void SetMoveButtons(bool canUp, bool canDown, bool canRemove)
    {
        _up.IsEnabled = canUp;
        _down.IsEnabled = canDown;
        _remove.IsEnabled = canRemove;
    }

    public void Load(WidgetValue value)
    {
        _loading = true;
        _loaded = value;
        LoadConnections();
        _label.Text = value.Label;
        _source.SelectedIndex = Array.IndexOf(Sources, value.Source);
        _metric.SelectedIndex = (int)value.System.Metric;
        LoadDrives(value.System.Target);
        _adapter.Text = value.System.Metric is SystemMetric.Network or SystemMetric.NetworkUp ? value.System.Target : "";
        SelectConnection(_haConnection, value.HomeAssistant.ConnectionId);
        _haMode.SelectedIndex = (int)value.HomeAssistant.Mode;
        _entity.Text = value.HomeAssistant.Mode == HomeAssistantMode.State ? value.HomeAssistant.Entities.FirstOrDefault() ?? "" : "";
        _entities.Text = value.HomeAssistant.Mode == HomeAssistantMode.Sum ? string.Join(Environment.NewLine, value.HomeAssistant.Entities) : "";
        _domain.Text = value.HomeAssistant.Domain;
        _countedState.Text = value.HomeAssistant.CountedState;
        _attribute.Text = value.HomeAssistant.Attribute;
        _area.Text = value.HomeAssistant.Area;
        SelectConnection(_unifiConnection, value.UniFi.ConnectionId);
        _unifiMetric.SelectedIndex = (int)value.UniFi.Metric;
        SelectConnection(_webConnection, value.Web.ConnectionId);
        _webUrl.Text = value.Web.Url;
        _jsonPath.Text = value.Web.JsonPath;
        _headerName.Text = value.Web.HeaderName;
        _shell.SelectedIndex = (int)value.Script.Shell;
        _script.Text = value.Script.Code;
        _scriptTimeout.Value = value.Script.TimeoutSeconds;
        _pingHost.Text = value.Ping.Host;
        _clockFormat.Text = value.Clock.Format;
        _timeZone.Text = value.Clock.TimeZone;

        var look = value.Look;
        _icon.Icon = look.Icon;
        _showLabel.IsChecked = look.ShowLabel;
        _color.Color = look.Color;
        _format.Text = look.Format;
        _unit.Text = look.Unit;
        _showUnit.IsChecked = look.ShowUnit;
        _decimals.SelectedIndex = look.Decimals + 1;
        _min.Text = Number(look.Min);
        _max.Text = Number(look.Max);
        _warning.Text = Number(look.WarningAbove);
        _critical.Text = Number(look.CriticalAbove);
        _lowIsBad.IsChecked = look.LowIsBad;
        _minWidth.Value = look.MinWidth;
        _showInBar.IsChecked = look.ShowInBar;
        _loading = false;
        ApplyVisibility();
        (_sourceKey, _lookKey) = Keys();
        ShowReading(null);
    }

    /// <summary>What the source and the look of the card are now (a control that only settles after it is shown changes nothing).</summary>
    private (string Source, string Look) Keys()
    {
        var value = SafeRead();
        return (System.Text.Json.JsonSerializer.Serialize(value with { Label = "", Look = new ValueLook() }), System.Text.Json.JsonSerializer.Serialize(value.Look) + value.Label);
    }

    /// <summary>The value as the card has it (the business layer checks it); a number that is none names its field.</summary>
    public WidgetValue Read()
    {
        foreach (var (box, field) in new[] { (_min, "Scale"), (_max, "Scale"), (_warning, "Thresholds"), (_critical, "Thresholds") })
        {
            if ((box.Text ?? "").Trim().Length > 0 && ParseNumber(box.Text) is null)
            {
                throw new BusinessException("Hier steht eine Zahl (z. B. 75 oder 1,5).", WidgetService.ValueField(_index, field));
            }
        }

        return SafeRead();
    }

    private WidgetValue SafeRead()
    {
        var metric = (SystemMetric)Math.Max(0, _metric.SelectedIndex);
        var mode = (HomeAssistantMode)Math.Max(0, _haMode.SelectedIndex);
        return new WidgetValue
        {
            Label = _label.Text ?? "",
            Source = Source,
            System = new SystemSourceOptions
            {
                Metric = metric,
                Target = metric is SystemMetric.Disk or SystemMetric.DiskFree ? _drive.SelectedItem is DriveChoice drive ? drive.Target : ""
                    : metric is SystemMetric.Network or SystemMetric.NetworkUp ? _adapter.Text ?? "" : "",
            },
            HomeAssistant = new HomeAssistantSourceOptions
            {
                ConnectionId = ConnectionOf(_haConnection),
                Mode = mode,
                Entities = mode == HomeAssistantMode.State ? [(_entity.Text ?? "").Trim()]
                    : (_entities.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
                Domain = _domain.Text ?? "",
                CountedState = _countedState.Text ?? "",
                Attribute = _attribute.Text ?? "",
                Area = _area.Text ?? "",
            },
            UniFi = new UniFiSourceOptions { ConnectionId = ConnectionOf(_unifiConnection), Metric = (UniFiMetric)Math.Max(0, _unifiMetric.SelectedIndex) },
            Web = new WebSourceOptions
            {
                ConnectionId = ConnectionOf(_webConnection),
                Url = _webUrl.Text ?? "",
                JsonPath = _jsonPath.Text ?? "",
                HeaderName = ConnectionOf(_webConnection) == Guid.Empty ? _headerName.Text ?? "" : "",
            },
            Script = new ScriptSourceOptions { Shell = (ScriptShell)Math.Max(0, _shell.SelectedIndex), Code = _script.Text ?? "", TimeoutSeconds = (int)(_scriptTimeout.Value ?? 20) },
            Ping = new PingSourceOptions { Host = _pingHost.Text ?? "" },
            Clock = new ClockSourceOptions { Format = _clockFormat.Text ?? "", TimeZone = _timeZone.Text ?? "" },
            Look = new ValueLook
            {
                Icon = _icon.Icon,
                ShowLabel = _showLabel.IsChecked == true,
                Format = _format.Text ?? "",
                Unit = _unit.Text ?? "",
                ShowUnit = _showUnit.IsChecked == true,
                Decimals = Math.Max(0, _decimals.SelectedIndex) - 1,
                Color = _color.Color,
                Min = ParseNumber(_min.Text),
                Max = ParseNumber(_max.Text),
                WarningAbove = ParseNumber(_warning.Text),
                CriticalAbove = ParseNumber(_critical.Text),
                LowIsBad = _lowIsBad.IsChecked == true,
                MinWidth = (int)(_minWidth.Value ?? 0),
                ShowInBar = _showInBar.IsChecked == true,
            },
        };
    }

    private void OnSourceChanged()
    {
        ApplyVisibility();
        OnSourceEdited();
    }

    private void OnSourceEdited()
    {
        if (_loading)
        {
            return;
        }

        var (source, look) = Keys();
        if (source == _sourceKey)
        {
            if (look != _lookKey)
            {
                _lookKey = look;
                Changed?.Invoke(this, EventArgs.Empty);
            }

            return;
        }

        (_sourceKey, _lookKey) = (source, look);
        ShowReading(null);
        SourceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnLookChanged()
    {
        if (_loading)
        {
            return;
        }

        var (_, look) = Keys();
        if (look != _lookKey)
        {
            _lookKey = look;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Only the fields of the chosen source (and within it: of the chosen kind) show.</summary>
    private void ApplyVisibility()
    {
        var source = Source;
        foreach (var (kind, panel) in _sourcePanels)
        {
            panel.IsVisible = kind == source;
        }

        var metric = (SystemMetric)Math.Max(0, _metric.SelectedIndex);
        _driveField.IsVisible = metric is SystemMetric.Disk or SystemMetric.DiskFree;
        _adapterField.IsVisible = metric is SystemMetric.Network or SystemMetric.NetworkUp;
        var mode = (HomeAssistantMode)Math.Max(0, _haMode.SelectedIndex);
        _entityField.IsVisible = _attributeField.IsVisible = mode == HomeAssistantMode.State;
        _entitiesField.IsVisible = mode == HomeAssistantMode.Sum;
        _domainField.IsVisible = _countedStateField.IsVisible = mode == HomeAssistantMode.Count;
        _areaField.IsVisible = mode == HomeAssistantMode.Area;
        _energyHint.IsVisible = mode == HomeAssistantMode.Energy;
        _headerNameField.IsVisible = ConnectionOf(_webConnection) == Guid.Empty;
        _entityState.IsVisible = _entityState.Text is { Length: > 0 };
    }

    /// <summary>The entities of the chosen Home Assistant, asked for once when the field gets the focus.</summary>
    private async Task LoadEntitiesAsync()
    {
        var connection = ConnectionOf(_haConnection);
        if (connection == Guid.Empty)
        {
            return;
        }

        if (!EntityCache.TryGetValue(connection, out var entities))
        {
            try
            {
                _entityState.Text = "Entitäten werden geladen …";
                ApplyVisibility();
                entities = await HomeAssistantEntities.ListAsync(connection);
                EntityCache[connection] = entities;
                _entityState.Text = $"{entities.Count} Entitäten – tippe einen Teil des Namens oder der ID.";
            }
            catch (BusinessException exception)
            {
                _entityState.Text = $"Die Entitäten ließen sich nicht laden: {exception.Message}";
                ApplyVisibility();
                return;
            }
        }

        _entity.ItemsSource = entities;
        ApplyVisibility();
    }

    /// <summary>The rooms of the chosen Home Assistant, asked for once when the field gets the focus.</summary>
    private async Task LoadAreasAsync()
    {
        var connection = ConnectionOf(_haConnection);
        if (connection == Guid.Empty)
        {
            return;
        }

        if (!AreaCache.TryGetValue(connection, out var areas))
        {
            try
            {
                areas = await HomeAssistantEntities.AreasAsync(connection);
                AreaCache[connection] = areas;
                _entityState.Text = areas.Count == 0 ? "In Home Assistant gibt es noch keine Bereiche." : $"Räume: {string.Join(", ", areas.Take(12))}{(areas.Count > 12 ? " …" : "")}";
            }
            catch (BusinessException exception)
            {
                _entityState.Text = $"Die Räume ließen sich nicht laden: {exception.Message}";
                ApplyVisibility();
                return;
            }
        }

        _area.ItemsSource = areas;
        ApplyVisibility();
    }

    /// <summary>The drives to choose: the system drive, every drive, the drives of this computer, and the one the value names.</summary>
    private void LoadDrives(string target)
    {
        var choices = new List<DriveChoice> { new("", OperatingSystem.IsWindows() ? "Systemlaufwerk" : "Startvolume"), new("*", "Alle Laufwerke (jedes ein Wert)") };
        try
        {
            // asked once for every card of a while (a form with several values, a list of templates)
            if (_drives is not { } known || DateTime.UtcNow - known.When > TimeSpan.FromSeconds(30))
            {
                _drives = (WidgetSources.Drives(), DateTime.UtcNow);
            }

            choices.AddRange(_drives.Value.Drives.Select(drive => new DriveChoice(drive, drive)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // the drives of this computer are not offered then
        }

        if (target.Length > 0 && choices.All(choice => choice.Target != target))
        {
            choices.Add(new DriveChoice(target, $"{target} (auf einem anderen Computer)"));
        }

        _drive.ItemsSource = choices;
        _drive.SelectedItem = choices.FirstOrDefault(choice => choice.Target == target) ?? choices[0];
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
        box.SelectedItem = choices.FirstOrDefault(choice => choice.Id == id) ?? (id == Guid.Empty ? choices.FirstOrDefault() : null);
    }

    private static Guid ConnectionOf(ComboBox box) => box.SelectedItem is ConnectionChoice choice ? choice.Id : Guid.Empty;

    private Control ConnectionRow(ComboBox box, ConnectionKind kind, bool optional = false)
    {
        AutomationProperties.SetName(box, $"Datenquelle {Texts.ConnectionKindName(kind)}");
        var add = PageLayout.Button("plus", "Neue Datenquelle …");
        add.Click += (_, _) => NewConnectionRequested?.Invoke(this, kind);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto"), ColumnSpacing = 8 };
        row.Children.Add(box);
        Grid.SetColumn(add, 1);
        row.Children.Add(add);
        return Field("Datenquelle", row, "Connection",
            optional ? "Optional: Adresse, Header und Schlüssel kommen dann von ihr." : "Eine Datenquelle für viele Werte: einmal anlegen, in jedem Widget wählen.");
    }

    private MatFormField Field(string label, Control content, string name, string? hint = null)
    {
        var field = FormFields.Field(label, content, WidgetService.ValueField(_index, name), hint);
        _fields.Add((field, name));
        return field;
    }

    private static StackPanel Column(params Control[] children)
    {
        var column = FormFields.Column(children);
        column.Margin = new Thickness(0);
        return column;
    }

    private static WrapPanel Row(params Control[] children)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        row.Children.AddRange(children);
        return row;
    }

    private static Control Labelled(string label, Control control, double width = 0)
    {
        if (width > 0)
        {
            control.Width = width;
        }
        else if (control is TextBox box)
        {
            box.Width = 110;
        }

        return new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(0, 0, 14, 6),
            Children = { new TextBlock { Text = label, FontSize = MatTokens.Type.FsSm }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted"), control },
        };
    }

    private static TextBlock SectionTitle(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 10, 0, 6) };

    private static Button IconButton(string icon, string name)
    {
        var button = new Button { Content = new MatIcon { Icon = icon, Size = 14 }, Padding = new Thickness(6), MinWidth = 0 };
        ToolTip.SetTip(button, name);
        return PageLayout.Named(button, name);
    }

    private static bool IsInButton(Visual visual)
    {
        for (var current = visual; current is not null; current = current.GetVisualParent())
        {
            if (current is Button)
            {
                return true;
            }
        }

        return false;
    }

    private static double? ParseNumber(string? text) =>
        (text ?? "").Trim() is { Length: > 0 } value && double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static string Number(double? value) => value is { } number ? number.ToString("0.##", WidgetFormat.German) : "";

    /// <summary>A data source in a choice.</summary>
    private sealed record ConnectionChoice(Guid Id, string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>A drive in the choice ("" the system drive, "*" every drive).</summary>
    private sealed record DriveChoice(string Target, string Name)
    {
        public override string ToString() => Name;
    }
}
