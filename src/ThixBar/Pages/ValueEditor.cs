using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;
using ThixBar.Dialogs;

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
    private static string[] DecimalChoices => [T("Automatisch", "Automatic"), "0", "1", "2", "3", "4"];
    private static (IReadOnlyList<string> Drives, DateTime When)? _drives;

    private readonly List<(MatFormField Field, string Name)> _fields = [];
    private readonly TextBlock _number = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _summary = new() { FontSize = MatTokens.Type.FsSm, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly MatIcon _chevron = new() { Icon = "chevron-down", Size = 16, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _up = IconButton("chevron-up", T("Nach oben", "Move up"));
    private readonly Button _down = IconButton("chevron-down", T("Nach unten", "Move down"));
    private readonly Button _remove = IconButton("trash", T("Wert entfernen", "Remove value"));
    private readonly StackPanel _body = new() { Spacing = 0, Margin = new Thickness(0, 6, 0, 0) };

    // Quelle
    private readonly TextBox _label = FormFields.TextBox(T("z. B. Download, Wohnzimmer, C:", "e.g. Download, Living room, C:"));
    private readonly ComboBox _source = new() { ItemsSource = Sources.Select(Texts.SourceName).ToList(), MinWidth = 260 };
    private readonly ComboBox _metric = new() { ItemsSource = Enum.GetValues<SystemMetric>().Select(Texts.MetricName).ToList(), MinWidth = 300 };
    private readonly ComboBox _drive = new() { MinWidth = 300 };
    private readonly TextBox _adapter = FormFields.TextBox(T("leer: alle Adapter zusammen (z. B. Ethernet, WLAN)", "empty: all adapters together (e.g. Ethernet, Wi-Fi)"));
    private readonly ComboBox _haConnection = new() { MinWidth = 300 };
    private readonly ComboBox _haMode = new() { ItemsSource = Enum.GetValues<HomeAssistantMode>().Select(Texts.HomeAssistantModeName).ToList(), MinWidth = 300 };
    private readonly AutoCompleteBox _entity = new() { MinWidth = 300, FilterMode = AutoCompleteFilterMode.Custom, MinimumPrefixLength = 0, MaxDropDownHeight = 320 };
    private readonly Button _pickEntity = PickButton(T("Entität auswählen", "Choose entity"));
    private readonly Border _entityRow = ChosenRow();
    private readonly TextBox _entities = new()
    {
        AcceptsReturn = true, MinHeight = 64, Watermark = T("sensor.steckdose_buero_leistung (eine Entität pro Zeile)", "sensor.office_plug_power (one entity per line)"), FontFamily = MatTheme.MonoFont(), IsVisible = false,
    };
    private readonly WrapPanel _entityChips = new() { Orientation = Orientation.Horizontal };
    private readonly Button _pickEntities = PickButton(T("Entitäten auswählen", "Choose entities"));
    private readonly CheckBox _entitiesAsText = new() { Content = T("Als Text bearbeiten", "Edit as text"), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _domain = new() { MinWidth = 300 };
    private readonly ComboBox _countedState = new() { IsEditable = true, MinWidth = 300, PlaceholderText = "on" };
    private readonly ComboBox _attribute = new() { IsEditable = true, MinWidth = 300, PlaceholderText = T("leer: der Zustand (z. B. current_temperature)", "empty: the state (e.g. current_temperature)") };
    private readonly AutoCompleteBox _area = new() { MinWidth = 300, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0, Watermark = T("Wohnzimmer", "Living room") };
    private readonly Button _pickArea = PickButton(T("Raum auswählen", "Choose room"));
    private readonly Border _areaRow = ChosenRow();
    private readonly TextBlock _entityState = new() { FontSize = MatTokens.Type.FsSm, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _energyHint = new()
    {
        Text = T("Nichts einzustellen: ThixBar übernimmt, was im Energie-Dashboard von Home Assistant eingetragen ist – Netz, Solar, Akku, Haus, Gas, "
               + "Wasser und Geräte; die Leistung jetzt aus seinen Leistungssensoren, die Energie von heute aus seiner Statistik. Als Darstellung passt „Energiefluss“.",
               "Nothing to set up: ThixBar takes what is entered in the energy dashboard of Home Assistant – grid, solar, battery, home, gas, "
               + "water and devices; the power now from its power sensors, today’s energy from its statistics. “Energy flow” fits as the display."),
        FontSize = MatTokens.Type.FsSm,
        TextWrapping = TextWrapping.Wrap,
        IsVisible = false,
    };
    private readonly ComboBox _unifiConnection = new() { MinWidth = 300 };
    private readonly ComboBox _unifiMetric = new() { ItemsSource = Enum.GetValues<UniFiMetric>().Select(Texts.UniFiMetricName).ToList(), MinWidth = 300 };
    private readonly ComboBox _fritzConnection = new() { MinWidth = 300 };
    private readonly ComboBox _fritzMetric = new() { ItemsSource = Enum.GetValues<FritzBoxMetric>().Select(Texts.FritzBoxMetricName).ToList(), MinWidth = 300 };
    private readonly TextBlock _fritzHint = new() { FontSize = MatTokens.Type.FsSm, TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _webConnection = new() { MinWidth = 300 };
    private readonly TextBox _webUrl = FormFields.TextBox("https://api.example.com/status");
    private readonly TextBox _jsonPath = FormFields.TextBox(T("data.temperature – leer: die Antwort als Text", "data.temperature – empty: the answer as text"), mono: true);
    private readonly TextBox _headerName = FormFields.TextBox(T("z. B. Authorization", "e.g. Authorization"));
    private readonly ComboBox _shell = new() { ItemsSource = Enum.GetValues<ScriptShell>().Select(Texts.ShellName).ToList(), MinWidth = 300 };
    private readonly TextBox _script = new() { AcceptsReturn = true, AcceptsTab = true, MinHeight = 160, MaxHeight = 340, TextWrapping = TextWrapping.NoWrap, FontFamily = MatTheme.MonoFont() };
    private readonly NumericUpDown _scriptTimeout = new() { Minimum = 1, Maximum = 600, Increment = 5, FormatString = "0", MinWidth = 160 };
    private readonly TextBox _pingHost = FormFields.TextBox(T("1.1.1.1 oder server.local", "1.1.1.1 or server.local"));
    private readonly TextBox _clockFormat = FormFields.TextBox("HH:mm");
    private readonly TextBox _timeZone = FormFields.TextBox(T("Europe/Berlin – leer: die Zeit dieses Computers", "Europe/Berlin – empty: this computer’s time"));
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
    private readonly CheckBox _showLabel = FormFields.Check(T("Namen in der Leiste zeigen (z. B. „C: 63 %“)", "Show the name in the bar (e.g. “C: 63%”)"));
    private readonly ColorChoice _color = new(T("Farbe des Werts", "Color of the value"));
    private readonly TextBox _format = FormFields.TextBox(T("leer: passend zur Quelle", "empty: to suit the source"), mono: true);
    private readonly TextBox _unit = FormFields.TextBox(T("leer: die der Quelle", "empty: the source’s"));
    private readonly CheckBox _showUnit = FormFields.Check(T("Einheit zeigen", "Show unit"));
    private readonly ComboBox _decimals = new() { ItemsSource = DecimalChoices, MinWidth = 140 };
    private readonly TextBox _min = FormFields.TextBox("0");
    private readonly TextBox _max = FormFields.TextBox(T("automatisch", "automatic"));
    private readonly TextBox _warning = FormFields.TextBox(T("z. B. 75", "e.g. 75"));
    private readonly TextBox _critical = FormFields.TextBox(T("z. B. 90", "e.g. 90"));
    private readonly CheckBox _lowIsBad = FormFields.Check(T("Niedrig ist schlecht (Akku, freier Platz)", "Low is bad (battery, free space)"));
    private readonly NumericUpDown _minWidth = new() { Minimum = 0, Maximum = 20, Increment = 1, FormatString = "0", MinWidth = 130 };
    private readonly CheckBox _showInBar = FormFields.Check(T("In der Leiste zeigen (sonst nur im Fenster)", "Show in the bar (otherwise only in the window)"));

    private int _index;
    private bool _loading;
    private bool _filling;
    private HomeAssistantCatalog? _catalog;
    private Guid _catalogConnection;

    /// <summary>The domain counted (Count) while its choice does not list it yet.</summary>
    private string _domainValue = "light";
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
        AutomationProperties.SetName(_source, T("Quelle", "Source"));
        AutomationProperties.SetName(_script, T("Skript", "Script"));
        AutomationProperties.SetName(_label, T("Name des Werts", "Name of the value"));
        AutomationProperties.SetName(_entity, T("Entität", "Entity"));
        AutomationProperties.SetName(_area, T("Raum", "Room"));
        AutomationProperties.SetName(_minWidth, T("Mindestbreite", "Minimum width"));
        AutomationProperties.SetName(_entities, T("Entitäten als Text", "Entities as text"));
        AutomationProperties.SetName(_domain, T("Domäne", "Domain"));
        AutomationProperties.SetName(_countedState, T("Gezählter Zustand", "Counted state"));
        AutomationProperties.SetName(_attribute, T("Attribut", "Attribute"));
        _entity.ItemFilter = (search, item) => item is EntityChoice choice && HomeAssistantEntities.Matches(choice, search);
        _entity.ItemSelector = (_, item) => item is EntityChoice choice ? choice.EntityId : "";
        _entity.Watermark = T("ID tippen – z. B. light.kueche – oder auswählen", "Type the ID – e.g. light.kitchen – or choose");
        _entity.FontFamily = MatTheme.MonoFont();
        _domain.ItemTemplate = new FuncDataTemplate<DomainChoice>((choice, _) => new TextBlock { Text = choice is null ? "" : Texts.DomainLine(choice) });
        _countedState.ItemTemplate = new FuncDataTemplate<StateChoice>((choice, _) => choice is null ? new Panel() : ChoiceLine(choice.State, $"{WidgetSources.StateWord(choice.State)} · {choice.Count}"));
        _attribute.ItemTemplate = new FuncDataTemplate<EntityAttribute>((attribute, _) => attribute is null ? new Panel() : ChoiceLine(attribute.Name, attribute.Value));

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

        _driveField = Field(T("Laufwerk", "Drive"), _drive, "Target",
            T("„Alle Laufwerke“ zeigt jedes Laufwerk des Computers, auf dem das Widget läuft, als eigenen Wert.", "“Every drive” shows each drive of the computer the widget runs on as a value of its own."));
        _adapterField = Field(T("Netzwerkadapter", "Network adapter"), _adapter, "Adapter");
        var entityBox = new StackPanel { Spacing = 8, Children = { PickRow(_entity, _pickEntity), _entityRow } };
        _entityField = Field(T("Entität", "Entity"), entityBox, "Entities",
            T("Auswählen – oder die ID tippen (Einstellungen › Entitäten in Home Assistant). Ein Licht lässt sich im Fenster schalten und dimmen, ein Thermostat einstellen.",
                "Choose – or type the ID (Settings › Entities in Home Assistant). A light can be switched and dimmed in the window, a thermostat set."));
        var entitiesBox = new StackPanel
        {
            Spacing = 8,
            Children = { _entityChips, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { _pickEntities, _entitiesAsText } }, _entities },
        };
        _entitiesField = Field(T("Entitäten", "Entities"), entitiesBox, "Entities", T("Ihre Zustände werden addiert – z. B. die Leistung mehrerer Steckdosen.", "Their states are added up – e.g. the power of several plugs."));
        _domainField = Field(T("Domäne", "Domain"), _domain, "Domain", T("Die Art der Entitäten, die gezählt werden – mit ihrer Anzahl in Home Assistant.", "The kind of entities that are counted – with their number in Home Assistant."));
        _countedStateField = Field(T("Gezählter Zustand", "Counted state"), _countedState, "CountedState",
            T("Die Zustände, die es in dieser Domäne gerade gibt – oder ein eigener (on, home, playing …).", "The states this domain has right now – or your own (on, home, playing …)."));
        _attributeField = Field(T("Attribut", "Attribute"), _attribute, "Attribute", T("Optional: ein Attribut statt des Zustands – daneben sein Wert jetzt.", "Optional: an attribute instead of the state – beside it its value now."));
        var areaBox = new StackPanel { Spacing = 8, Children = { PickRow(_area, _pickArea), _areaRow } };
        _areaField = Field(T("Raum", "Room"), areaBox, "Area",
            T("Ein Bereich von Home Assistant: in der Leiste Temperatur und Lichter, im Fenster alles darin zum Schalten.", "An area of Home Assistant: temperature and lights in the bar, everything in it to switch in the window."));
        _headerNameField = Field(T("Header für den Schlüssel", "Header for the key"), _headerName, "HeaderName",
            T("Optional. Den Wert gibst du unter den Werten ein; er bleibt auf diesem Computer.", "Optional. You enter the value below the values; it stays on this computer."));

        _sourcePanels[WidgetSource.System] = Column(Field(T("Messwert", "Metric"), _metric, "Metric"), _driveField, _adapterField);
        _sourcePanels[WidgetSource.HomeAssistant] = Column(
            ConnectionRow(_haConnection, ConnectionKind.HomeAssistant),
            Field(T("Art", "Kind"), _haMode, "HaMode"), _entityField, _entitiesField, _domainField, _countedStateField, _attributeField, _areaField, _energyHint, _entityState);
        _sourcePanels[WidgetSource.UniFi] = Column(ConnectionRow(_unifiConnection, ConnectionKind.UniFi), Field(T("Messwert", "Metric"), _unifiMetric, "UniFiMetric"));
        _sourcePanels[WidgetSource.FritzBox] = Column(ConnectionRow(_fritzConnection, ConnectionKind.FritzBox), Field(T("Messwert", "Metric"), _fritzMetric, "FritzBoxMetric"), _fritzHint);
        _sourcePanels[WidgetSource.Web] = Column(
            ConnectionRow(_webConnection, ConnectionKind.Web, optional: true),
            Field(T("Adresse", "Address"), _webUrl, "WebUrl",
                T("Mit Datenquelle genügt der Pfad (/api/status). Werte mit derselben Adresse fragen sie nur einmal ab.", "With a data source the path is enough (/api/status). Values with the same address ask it only once.")),
            Field(T("JSON-Pfad", "JSON path"), _jsonPath, "JsonPath",
                T("Namen mit Punkt, Index in Klammern: data.sensors[0].value – leer: die erste Zeile der Antwort.", "Names with a dot, an index in brackets: data.sensors[0].value – empty: the first line of the answer.")),
            _headerNameField);
        _sourcePanels[WidgetSource.Script] = Column(
            Field(T("Shell", "Shell"), _shell, "Shell"),
            Field(T("Skript", "Script"), _script, "Script",
                T("Die Ausgabe wird zum Wert: eine Zeile Text (eine Zahl darin ist der Wert) – oder JSON mit text, value, unit, status, icon, color (auch als Hex-Wert), tooltip, details; mehrere Werte als {\"values\": [{\"label\": …, \"value\": …}]}.",
                    "The output becomes the value: a line of text (a number in it is the value) – or JSON with text, value, unit, status, icon, color (also as a hex value), tooltip, details; several values as {\"values\": [{\"label\": …, \"value\": …}]}.")),
            Field(T("Längste Laufzeit (Sekunden)", "Longest run time (seconds)"), _scriptTimeout, "ScriptTimeout"));
        _sourcePanels[WidgetSource.Ping] = Column(Field(T("Rechner", "Host"), _pingHost, "PingHost"));
        _sourcePanels[WidgetSource.Clock] = Column(
            Field(T("Format", "Format"), _clockFormat, "ClockFormat", T("HH:mm · HH:mm:ss · ddd dd.MM. HH:mm", "HH:mm · h:mm tt · ddd MM/dd h:mm tt")),
            Field(T("Zeitzone", "Time zone"), _timeZone, "TimeZone"));

        var sources = new StackPanel();
        foreach (var panel in _sourcePanels.Values)
        {
            sources.Children.Add(panel);
        }

        var scale = Row(Labelled(T("Anfang", "Start"), _min), Labelled(T("Ende", "End"), _max));
        var thresholds = Row(Labelled(T("Gelb ab", "Yellow from"), _warning), Labelled(T("Rot ab", "Red from"), _critical));
        var lookRow = Row(Labelled(T("Farbe", "Color"), _color), Labelled(T("Symbol", "Icon"), _icon), Labelled(T("Nachkommastellen", "Decimals"), _decimals),
            Labelled(T("Mindestbreite (Zeichen)", "Minimum width (characters)"), _minWidth));
        ToolTip.SetTip(_minWidth, T("0: automatisch – so breit wie der größte Wert der Skala, und nie schmaler, solange ThixBar läuft.",
            "0: automatic – as wide as the largest value of the scale, and never narrower while ThixBar runs."));
        var look = Column(
            SectionTitle(T("Aussehen des Werts", "Look of the value")),
            Field(T("Darstellung", "Display"), lookRow, "Look",
                T("Automatisch: die Farbe der Leiste im Text, eine eigene Farbe je Wert in Kurven, Balken und Ringen. Über einer Schwelle wird der Wert gelb oder rot.",
                    "Automatic: the color of the bar in text, a color of its own for each value in graphs, bars and rings. Above a threshold the value turns yellow or red.")),
            _showLabel,
            Row(Labelled(T("Format", "Format"), _format, 280), Labelled(T("Einheit", "Unit"), _unit, 120)),
            _showUnit,
            Field(T("Skala (Balken, Ring, Kurve)", "Scale (bars, ring, graph)"), scale, "Scale", T("Leer: 0 bis zum größten Wert – Prozent von 0 bis 100.", "Empty: 0 to the largest value – percent from 0 to 100.")),
            Field(T("Schwellen", "Thresholds"), thresholds, "Thresholds"),
            _lowIsBad,
            _showInBar);
        ToolTip.SetTip(_format, WidgetFormat.Placeholders);

        _body.Children.Add(Column(Field(T("Name", "Name"), _label, "Label", T("Im Fenster, in der Legende – und in der Leiste, wenn gewünscht.", "In the window, in the legend – and in the bar, if you like.")),
            Field(T("Quelle", "Source"), _source, "Source")));
        _body.Children.Add(sources);
        _body.Children.Add(look);
        Child = new StackPanel { Children = { head, _body } };

        _source.SelectionChanged += (_, _) => OnSourceChanged();
        _metric.SelectionChanged += (_, _) => OnSourceChanged();
        _haMode.SelectionChanged += (_, _) => OnSourceChanged();
        _haConnection.SelectionChanged += (_, _) => OnSourceChanged();
        _webConnection.SelectionChanged += (_, _) => OnSourceChanged();
        _headerName.TextChanged += (_, _) => OnSourceChanged();
        _entity.GotFocus += async (_, _) => await LoadCatalogAsync();
        _area.GotFocus += async (_, _) => await LoadCatalogAsync();
        _entity.TextChanged += (_, _) =>
        {
            ShowEntity();
            FillAttributes();
            OnSourceEdited();
        };
        _area.TextChanged += (_, _) =>
        {
            ShowArea();
            OnSourceEdited();
        };
        _entities.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
            {
                ShowChips();
            }
        };
        _entitiesAsText.IsCheckedChanged += (_, _) => _entities.IsVisible = _entitiesAsText.IsChecked == true;
        _pickEntity.Click += async (_, _) => await PickAsync(EntityPickerMode.One);
        _pickEntities.Click += async (_, _) => await PickAsync(EntityPickerMode.Several);
        _pickArea.Click += async (_, _) => await PickAsync(EntityPickerMode.Room);
        _domain.SelectionChanged += (_, _) =>
        {
            if (_filling || _domain.SelectedItem is not DomainChoice choice)
            {
                return;
            }

            _domainValue = choice.Domain;
            FillStates();
            OnSourceEdited();
        };
        foreach (var box in new[] { _countedState, _attribute })
        {
            box.PropertyChanged += (_, e) =>
            {
                if (e.Property == ComboBox.TextProperty && !_filling)
                {
                    OnSourceEdited();
                }
            };
        }

        AttachedToVisualTree += async (_, _) => await LoadCatalogAsync();
        foreach (var box in new[] { _entities, _adapter, _webUrl, _jsonPath, _pingHost, _clockFormat, _timeZone, _script })
        {
            box.TextChanged += (_, _) => OnSourceEdited();
        }

        foreach (var box in new[] { _drive, _unifiConnection, _unifiMetric, _fritzConnection, _shell })
        {
            box.SelectionChanged += (_, _) => OnSourceEdited();
        }

        _fritzMetric.SelectionChanged += (_, _) =>
        {
            ApplyVisibility();
            OnSourceEdited();
        };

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
            _number.Text = F("Wert {0}", "Value {0}", value + 1);
            AutomationProperties.SetName(this, F("Wert {0}", "Value {0}", value + 1));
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

    public Button PickEntityButton => _pickEntity;

    public Button PickEntitiesButton => _pickEntities;

    public Button PickAreaButton => _pickArea;

    /// <summary>The chosen entity (or room) as a row under its field – null while none is known.</summary>
    public Control? ChosenEntityRow => _entityRow.IsVisible ? _entityRow.Child : null;

    public Control? ChosenAreaRow => _areaRow.IsVisible ? _areaRow.Child : null;

    /// <summary>The entities of a sum as chips (named by their ids).</summary>
    public IReadOnlyList<Control> EntityChips => _entityChips.Children.Where(child => child is Border).ToList();

    public TextBox EntitiesBox => _entities;

    public CheckBox EntitiesAsTextBox => _entitiesAsText;

    public ComboBox DomainBox => _domain;

    public ComboBox CountedStateBox => _countedState;

    public ComboBox AttributeBox => _attribute;

    /// <summary>The picker while it is open.</summary>
    public EntityPickerDialog? OpenPicker { get; private set; }

    /// <summary>What the form knows of the chosen Home Assistant (null: not loaded yet).</summary>
    public HomeAssistantCatalog? Catalog => _catalog is not null && _catalogConnection == ConnectionOf(_haConnection) ? _catalog : null;

    /// <summary>The line under the fields of Home Assistant (loading, an error).</summary>
    public string StateLine => _entityState.Text ?? "";

    public ComboBox ConnectionBox => _haConnection;

    public ComboBox FritzBoxConnectionBox => _fritzConnection;

    public ComboBox FritzBoxMetricBox => _fritzMetric;

    /// <summary>What the fields of a FRITZ!Box say about signing in for the chosen value.</summary>
    public string FritzBoxHint => _fritzHint.Text ?? "";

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
        _domainValue = value.HomeAssistant.Domain;
        _countedState.Text = value.HomeAssistant.CountedState;
        _attribute.Text = value.HomeAssistant.Attribute;
        _area.Text = value.HomeAssistant.Area;
        RefreshChoices();
        SelectConnection(_unifiConnection, value.UniFi.ConnectionId);
        _unifiMetric.SelectedIndex = (int)value.UniFi.Metric;
        SelectConnection(_fritzConnection, value.FritzBox.ConnectionId);
        _fritzMetric.SelectedIndex = (int)value.FritzBox.Metric;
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
                throw new BusinessException(T("Hier steht eine Zahl (z. B. 75 oder 1,5).", "A number goes here (e.g. 75 or 1.5)."), WidgetService.ValueField(_index, field));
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
                Domain = _domain.SelectedItem is DomainChoice domain ? domain.Domain : _domainValue,
                CountedState = _countedState.Text ?? "",
                Attribute = _attribute.Text ?? "",
                Area = _area.Text ?? "",
            },
            UniFi = new UniFiSourceOptions { ConnectionId = ConnectionOf(_unifiConnection), Metric = (UniFiMetric)Math.Max(0, _unifiMetric.SelectedIndex) },
            FritzBox = new FritzBoxSourceOptions { ConnectionId = ConnectionOf(_fritzConnection), Metric = (FritzBoxMetric)Math.Max(0, _fritzMetric.SelectedIndex) },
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
        if (!_loading)
        {
            RefreshChoices();
        }

        OnSourceEdited();
        _ = LoadCatalogAsync();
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
        _fritzHint.Text = (FritzBoxMetric)Math.Max(0, _fritzMetric.SelectedIndex) switch
        {
            FritzBoxMetric.Throughput or FritzBoxMetric.Download or FritzBoxMetric.Upload or FritzBoxMetric.Line or FritzBoxMetric.InternetStatus =>
                T("Ohne Anmeldung, wenn in der FRITZ!Box „Statusinformationen über UPnP übertragen“ an ist (Heimnetz › Netzwerk › Netzwerkeinstellungen) – sonst mit Benutzer und Kennwort der Datenquelle.",
                    "Without sign-in if “Transmit status information over UPnP” is on in the FRITZ!Box (Home Network › Network › Network Settings) – otherwise with the user and password of the data source."),
            FritzBoxMetric.GuestWifi =>
                T("Braucht Benutzer und Kennwort; zum Schalten das Recht „FRITZ!Box Einstellungen“. Als Darstellung passt „Schalter“ – ein Klick schaltet das Gästenetz.",
                    "Needs a user and password; to switch, the right “FRITZ!Box Settings”. “Switch” fits as the display – a click switches the guest network."),
            _ => T("Braucht Benutzer und Kennwort der Datenquelle (FRITZ!Box › System › FRITZ!Box-Benutzer).", "Needs the user and password of the data source (FRITZ!Box › System › FRITZ!Box Users)."),
        };
        _headerNameField.IsVisible = ConnectionOf(_webConnection) == Guid.Empty;
        _entityState.IsVisible = _entityState.Text is { Length: > 0 };
        var hasConnection = ConnectionOf(_haConnection) != Guid.Empty;
        _pickEntity.IsEnabled = _pickEntities.IsEnabled = _pickArea.IsEnabled = hasConnection;
    }

    /// <summary>
    /// The catalog of the chosen Home Assistant (entities with state and room, the rooms) – asked for when the fields of Home Assistant show, kept
    /// a minute by the business layer: the choices, the row of the chosen entity, the chips of a sum follow it.
    /// </summary>
    private async Task<HomeAssistantCatalog?> LoadCatalogAsync()
    {
        var connection = ConnectionOf(_haConnection);
        var mode = (HomeAssistantMode)Math.Max(0, _haMode.SelectedIndex);
        if (connection == Guid.Empty || Source != WidgetSource.HomeAssistant || mode == HomeAssistantMode.Energy || VisualRoot is null)
        {
            return null;
        }

        try
        {
            if (Catalog is null)
            {
                _entityState.Text = T("Entitäten werden geladen …", "Loading entities …");
                ApplyVisibility();
            }

            var catalog = await HomeAssistantEntities.CatalogAsync(connection);
            if (ConnectionOf(_haConnection) != connection)
            {
                return null;
            }

            var changed = !ReferenceEquals(catalog, Catalog);
            (_catalog, _catalogConnection) = (catalog, connection);
            if (_entityState.Text == T("Entitäten werden geladen …", "Loading entities …")
                || _entityState.Text?.StartsWith(T("Die Entitäten ließen sich nicht laden", "The entities could not be loaded"), StringComparison.Ordinal) == true)
            {
                _entityState.Text = "";
            }

            if (changed)
            {
                RefreshChoices();
            }

            ApplyVisibility();
            return catalog;
        }
        catch (BusinessException exception)
        {
            _entityState.Text = F("Die Entitäten ließen sich nicht laden: {0}", "The entities could not be loaded: {0}", exception.Message);
            ApplyVisibility();
            return null;
        }
    }

    /// <summary>Opens the picker (one entity, several, a room) and puts what was taken into the field.</summary>
    private async Task PickAsync(EntityPickerMode mode)
    {
        var catalog = await LoadCatalogAsync();
        if (catalog is null || OpenPicker is not null)
        {
            return;
        }

        IEnumerable<string> chosen = mode switch
        {
            EntityPickerMode.Several => SumEntities(),
            EntityPickerMode.Room => [_area.Text ?? ""],
            _ => [_entity.Text ?? ""],
        };
        var picker = new EntityPickerDialog(ConnectionOf(_haConnection), catalog, mode, chosen);
        OpenPicker = picker;
        try
        {
            var taken = await picker.PickAsync(Ui.WindowOf(this));
            switch (mode)
            {
                case EntityPickerMode.Several when taken is { Count: > 0 }:
                    _entities.Text = string.Join(Environment.NewLine, taken);
                    break;
                case EntityPickerMode.Room when taken is { Count: > 0 }:
                    _area.Text = taken[0];
                    break;
                case EntityPickerMode.One when taken is { Count: > 0 }:
                    _entity.Text = taken[0];
                    break;
            }

            // "Neu laden" in the picker: the form shows the new states too
            await LoadCatalogAsync();
        }
        finally
        {
            OpenPicker = null;
        }
    }

    /// <summary>The choices that come from the catalog: the entities and rooms to type, the domains, states and attributes, the rows and chips.</summary>
    private void RefreshChoices()
    {
        var catalog = Catalog;
        _entity.ItemsSource = catalog?.Entities;
        _area.ItemsSource = catalog?.Rooms.Select(room => room.Name).ToList();
        FillDomains();
        FillStates();
        FillAttributes();
        ShowEntity();
        ShowArea();
        ShowChips();
    }

    /// <summary>The domains present with their counts (Count); the one of the value stays even when Home Assistant has none of it.</summary>
    private void FillDomains()
    {
        var catalog = Catalog;
        var domains = catalog is null ? [] : HomeAssistantEntities.Domains(catalog.Entities).ToList();
        if (_domainValue.Trim().Length > 0 && domains.All(choice => choice.Domain != _domainValue))
        {
            domains.Insert(0, new DomainChoice(_domainValue, catalog is null ? -1 : 0));
        }

        _filling = true;
        _domain.ItemsSource = domains;
        _domain.SelectedItem = domains.FirstOrDefault(choice => choice.Domain == _domainValue);
        _filling = false;
    }

    /// <summary>The states seen in the domain (Count) – the text typed stays.</summary>
    private void FillStates()
    {
        var text = _countedState.Text ?? "";
        var catalog = Catalog;
        _filling = true;
        _countedState.ItemsSource = catalog is null ? [] : HomeAssistantEntities.States(catalog.Entities, _domainValue);
        _countedState.Text = text;
        _filling = false;
    }

    /// <summary>The attributes of the chosen entity with their values now (State) – the text typed stays.</summary>
    private void FillAttributes()
    {
        var text = _attribute.Text ?? "";
        var entity = Catalog?.Find(_entity.Text ?? "");
        _filling = true;
        _attribute.ItemsSource = entity?.Attributes ?? [];
        _attribute.Text = text;
        _filling = false;
    }

    /// <summary>The chosen entity as a row under its field (icon, name, id, state, room) – or why it is not known.</summary>
    private void ShowEntity()
    {
        var id = (_entity.Text ?? "").Trim();
        var catalog = Catalog;
        var entity = id.Length > 0 ? catalog?.Find(id) : null;
        _entityRow.Child = entity is not null ? EntityViews.Row(entity)
            : catalog is not null && id.Length > 0 ? Hint(F("„{0}“ kennt Home Assistant nicht – oder noch nicht: „Auswählen …“ › Neu laden.", "Home Assistant does not know “{0}” – or not yet: “Choose …” › Reload.", id))
            : null;
        _entityRow.IsVisible = _entityRow.Child is not null;
    }

    /// <summary>The chosen room as a row under its field (what is in it, how many entities) – or why the rooms are not known.</summary>
    private void ShowArea()
    {
        var name = (_area.Text ?? "").Trim();
        var catalog = Catalog;
        var room = name.Length > 0 ? catalog?.FindRoom(name) : null;
        _areaRow.Child = room is not null ? EntityViews.RoomRow(room)
            : catalog is { RoomsProblem.Length: > 0 } ? Hint(catalog.RoomsProblem)
            : catalog is not null && name.Length > 0 ? Hint(F("Den Raum „{0}“ kennt Home Assistant nicht.", "Home Assistant does not know the room “{0}”.", name))
            : null;
        _areaRow.IsVisible = _areaRow.Child is not null;
    }

    /// <summary>The entities of a sum as chips, each with a button that takes it out.</summary>
    private void ShowChips()
    {
        _entityChips.Children.Clear();
        var ids = SumEntities();
        foreach (var id in ids)
        {
            _entityChips.Children.Add(EntityViews.Chip(id, Catalog?.Find(id), () =>
                _entities.Text = string.Join(Environment.NewLine, SumEntities().Where(other => other != id))));
        }

        if (ids.Count == 0)
        {
            _entityChips.Children.Add(Hint(T("Noch keine Entität gewählt.", "No entity chosen yet.")));
        }
    }

    private List<string> SumEntities() => (_entities.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>The drives to choose: the system drive, every drive, the drives of this computer, and the one the value names.</summary>
    private void LoadDrives(string target)
    {
        var choices = new List<DriveChoice>
        {
            new("", OperatingSystem.IsWindows() ? T("Systemlaufwerk", "System drive") : T("Startvolume", "Startup disk")),
            new("*", T("Alle Laufwerke (jedes ein Wert)", "Every drive (each a value)")),
        };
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
            choices.Add(new DriveChoice(target, F("{0} (auf einem anderen Computer)", "{0} (on another computer)", target)));
        }

        _drive.ItemsSource = choices;
        _drive.SelectedItem = choices.FirstOrDefault(choice => choice.Target == target) ?? choices[0];
    }

    /// <summary>The data sources of each kind, in the choices of the source panels (the web choice also offers "none").</summary>
    private void LoadConnections()
    {
        _haConnection.ItemsSource = ConnectionService.OfKind(ConnectionKind.HomeAssistant).Select(connection => new ConnectionChoice(connection.Id, connection.Name)).ToList();
        _unifiConnection.ItemsSource = ConnectionService.OfKind(ConnectionKind.UniFi).Select(connection => new ConnectionChoice(connection.Id, connection.Name)).ToList();
        _fritzConnection.ItemsSource = ConnectionService.OfKind(ConnectionKind.FritzBox).Select(connection => new ConnectionChoice(connection.Id, connection.Name)).ToList();
        _webConnection.ItemsSource = new[] { new ConnectionChoice(Guid.Empty, T("Keine – eigene Adresse", "None – own address")) }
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
        AutomationProperties.SetName(box, F("Datenquelle {0}", "Data source {0}", Texts.ConnectionKindName(kind)));
        var add = PageLayout.Button("plus", T("Neue Datenquelle …", "New data source …"));
        add.Click += (_, _) => NewConnectionRequested?.Invoke(this, kind);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto"), ColumnSpacing = 8 };
        row.Children.Add(box);
        Grid.SetColumn(add, 1);
        row.Children.Add(add);
        return Field(T("Datenquelle", "Data source"), row, "Connection",
            optional
                ? T("Optional: Adresse, Header und Schlüssel kommen dann von ihr.", "Optional: address, header and key then come from it.")
                : T("Eine Datenquelle für viele Werte: einmal anlegen, in jedem Widget wählen.", "One data source for many values: create it once, choose it in every widget."));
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

    /// <summary>"Auswählen …": opens the picker (its name says what it picks).</summary>
    private static Button PickButton(string name) => PageLayout.Named(new Button { Content = new IconLabel { Icon = "search", Text = T("Auswählen …", "Choose …") } }, name);

    /// <summary>The field to type in with "Auswählen …" beside it.</summary>
    private static Grid PickRow(Control box, Button pick)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto"), ColumnSpacing = 8 };
        row.Children.Add(box);
        Grid.SetColumn(pick, 1);
        row.Children.Add(pick);
        return row;
    }

    /// <summary>The card under a field that shows what is chosen.</summary>
    private static Border ChosenRow()
    {
        var row = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(10, 8), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 420, IsVisible = false };
        return row.Use(BorderBrushProperty, "Mat.Border").Use(BackgroundProperty, "Mat.Surface").Use(CornerRadiusProperty, "Mat.Radius");
    }

    /// <summary>A choice of a list: its value in mono, what it means or is now muted beside it.</summary>
    private static Control ChoiceLine(string value, string meaning) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Spacing = 10,
        Children =
        {
            new TextBlock { Text = value, FontFamily = MatTheme.MonoFont() },
            new TextBlock { Text = meaning.Length > 60 ? meaning[..60] + " …" : meaning, MaxWidth = 360, TextTrimming = TextTrimming.CharacterEllipsis }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted"),
        },
    };

    private static TextBlock Hint(string text) =>
        new TextBlock { Text = text, FontSize = MatTokens.Type.FsSm, TextWrapping = TextWrapping.Wrap }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");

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

    private static string Number(double? value) => value is { } number ? number.ToString("0.##", WidgetFormat.Culture) : "";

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
