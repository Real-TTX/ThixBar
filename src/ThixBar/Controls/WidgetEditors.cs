using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixBar.Bar;
using ThixBar.Core.Models;

namespace ThixBar.Controls;

/// <summary>A choice of a widget icon: the icon and its name in every row (one code base for every icon choice).</summary>
internal sealed class IconChoice : ComboBox
{
    public IconChoice()
    {
        ItemsSource = new[] { "" }.Concat(WidgetIcons.Offered).ToList();
        MinWidth = 220;
        MaxDropDownHeight = 360;
        ItemTemplate = new FuncDataTemplate<string>((name, _) => new IconLabel { Icon = string.IsNullOrEmpty(name) ? "x" : name, Text = string.IsNullOrEmpty(name) ? "Kein Symbol" : name });
        AutomationProperties.SetName(this, "Symbol");
    }

    protected override Type StyleKeyOverride => typeof(ComboBox);

    /// <summary>The icon chosen; one the choices do not offer (a script's, a newer version's) is kept as it is when it exists.</summary>
    public string Icon
    {
        get => SelectedItem as string ?? "";
        set
        {
            if (value.Length > 0 && !WidgetIcons.Offered.Contains(value) && WidgetIcons.Find(value) is not null)
            {
                ItemsSource = new[] { "", value }.Concat(WidgetIcons.Offered).ToList();
            }

            SelectedItem = ItemsSource?.Cast<string>().Contains(value) == true ? value : "";
        }
    }
}

/// <summary>
/// A choice of a widget colour – ONE code base for every colour of the form: a button with the swatch and the name; it opens the colours of the
/// theme (they follow light and dark: Automatisch, Akzent, Grün …; Keine where a ground may go) and "Eigene Farbe" – a spectrum with sliders,
/// hex input and opacity, the same colour in light and dark.
/// </summary>
internal sealed class ColorChoice : Button
{
    private readonly Border _swatch = new() { Width = 16, Height = 16, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _name = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _flyoutContent = new() { Spacing = 8, Margin = new Thickness(4) };
    private readonly Flyout _flyout = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };
    private ColorView? _custom;
    private readonly bool _allowNone;
    private WidgetColor _color;
    private bool _loading;

    public ColorChoice(string name, bool allowNone = false)
    {
        _allowNone = allowNone;
        _swatch.Use(Border.BorderBrushProperty, "Mat.Border");
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _swatch, _name, new MatIcon { Icon = "chevron-down", Size = 14, VerticalAlignment = VerticalAlignment.Center } } };
        MinWidth = 150;
        HorizontalContentAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(this, name);
        var swatches = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = 300 };
        foreach (var color in WidgetPalette.All.Concat(allowNone ? [WidgetColor.None] : []))
        {
            var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
            swatch.Use(Border.BorderBrushProperty, "Mat.Border");
            swatch.AttachedToVisualTree += (_, _) => swatch.Background = color.IsNone ? null : WidgetPalette.Brush(color, WidgetPalette.IsDark(swatch));
            var pick = new Button { Content = swatch, Padding = new Thickness(3), Margin = new Thickness(0, 0, 4, 4), MinWidth = 0 };
            ToolTip.SetTip(pick, Texts.ColorName(color));
            AutomationProperties.SetName(pick, Texts.ColorName(color));
            pick.Click += (_, _) =>
            {
                Color = color;
                _flyout.Hide();
                Changed?.Invoke(this, EventArgs.Empty);
            };
            swatches.Children.Add(pick);
        }

        _flyoutContent.Children.Add(Caption("Farben des Themas (hell und dunkel)"));
        _flyoutContent.Children.Add(swatches);
        _flyoutContent.Children.Add(Caption("Eigene Farbe"));
        _flyout.Content = _flyoutContent;
        // the colour picker is made when it is opened the first time (a form has many colour choices)
        _flyout.Opening += (_, _) => Picker();
        Flyout = _flyout;
        Color = WidgetColor.Default;
    }

    protected override Type StyleKeyOverride => typeof(Button);

    /// <summary>The person picked a colour.</summary>
    public event EventHandler? Changed;

    public WidgetColor Color
    {
        get => _color;
        set
        {
            _color = value.IsNone && !_allowNone ? WidgetColor.Default : value;
            _name.Text = Texts.ColorName(_color);
            ApplySwatch();
            ShowInPicker();
        }
    }

    /// <summary>The picker of "Eigene Farbe" (spectrum, sliders, hex, opacity) – made once.</summary>
    internal ColorView Picker()
    {
        if (_custom is { } existing)
        {
            return existing;
        }

        var picker = new ColorView { IsAlphaEnabled = true, IsColorPaletteVisible = false, IsAccentColorsVisible = false, Width = 300 };
        picker.ColorChanged += (_, e) =>
        {
            if (_loading)
            {
                return;
            }

            var picked = e.NewColor;
            Color = WidgetColor.FromRgb(picked.R, picked.G, picked.B, picked.A);
            Changed?.Invoke(this, EventArgs.Empty);
        };
        _custom = picker;
        _flyoutContent.Children.Add(picker);
        ShowInPicker();
        return picker;
    }

    private void ShowInPicker()
    {
        if (_custom is null || !_color.TryGetRgb(out var red, out var green, out var blue, out var alpha))
        {
            return;
        }

        _loading = true;
        _custom.Color = new Avalonia.Media.Color(alpha, red, green, blue);
        _loading = false;
    }

    private void ApplySwatch() => _swatch.Background = _color.IsNone ? null : WidgetPalette.Brush(_color, WidgetPalette.IsDark(this));

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ApplySwatch();
    }

    private static TextBlock Caption(string text) => new TextBlock { Text = text, FontSize = MatTokens.Type.FsSm, FontWeight = FontWeight.SemiBold }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
}

/// <summary>
/// One action of a widget (the click, or a quick action of its window) – ONE code base for both: what it does, and only the fields that kind
/// needs (the address, the program and its arguments, the service and its entity, the entity to switch, the dashboard with its size, the data
/// source of Home Assistant or the FRITZ!Box, what the guest network does, the script with its shell). A quick action also has a label and an icon
/// and can be removed.
/// </summary>
internal sealed class ActionEditor : Border
{
    private static readonly ActionKind[] ClickKinds = Enum.GetValues<ActionKind>();
    private static readonly ActionKind[] QuickKinds =
        [ActionKind.OpenUrl, ActionKind.RunScript, ActionKind.HomeAssistantService, ActionKind.ToggleEntity, ActionKind.HomeAssistantDashboard, ActionKind.FritzBoxGuestNetwork, ActionKind.OpenProgram, ActionKind.Refresh];

    private readonly bool _isQuick;
    private readonly ComboBox _kind = new() { MinWidth = 260 };
    private readonly TextBox _label = FormFields.TextBox("Beschriftung des Knopfs");
    private readonly IconChoice _icon = new();
    private readonly TextBox _target = FormFields.TextBox();
    private readonly TextBox _argument = FormFields.TextBox();
    private readonly ComboBox _connection = new() { MinWidth = 260 };
    private readonly ComboBox _guest = new() { ItemsSource = Texts.GuestTargets.Select(target => target.Name).ToList(), MinWidth = 260 };
    private readonly NumericUpDown _width = new() { Minimum = 240, Maximum = 2000, Increment = 20, FormatString = "0", MinWidth = 130 };
    private readonly NumericUpDown _height = new() { Minimum = 240, Maximum = 1600, Increment = 20, FormatString = "0", MinWidth = 130 };
    private readonly ComboBox _shell = new() { ItemsSource = Enum.GetValues<ScriptShell>().Select(Texts.ShellName).ToList(), MinWidth = 260 };
    private readonly TextBox _code = new() { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, MinHeight = 80, MaxHeight = 200, FontFamily = MatTheme.MonoFont() };
    private readonly MatFormField _labelField;
    private readonly MatFormField _iconField;
    private readonly MatFormField _targetField;
    private readonly MatFormField _argumentField;
    private readonly MatFormField _connectionField;
    private readonly MatFormField _guestField;
    private readonly MatFormField _sizeField;
    private readonly MatFormField _shellField;
    private readonly MatFormField _codeField;
    private readonly Button _remove = PageLayout.Button("trash", "Entfernen");

    public ActionEditor(bool isQuick, string field)
    {
        _isQuick = isQuick;
        _kind.ItemsSource = (isQuick ? QuickKinds : ClickKinds).Select(Texts.ActionName).ToList();
        AutomationProperties.SetName(_kind, isQuick ? "Art der Schnellaktion" : "Bei Klick");
        AutomationProperties.SetName(_connection, "Datenquelle der Aktion");
        AutomationProperties.SetName(_guest, "Gästenetz");
        _labelField = FormFields.Field("Beschriftung", _label, field);
        _iconField = FormFields.Field("Symbol", _icon, field);
        _targetField = FormFields.Field("Adresse", _target, field);
        _argumentField = FormFields.Field("Entität", _argument, field);
        _connectionField = FormFields.Field("Home Assistant", _connection, field, "Leer: die Datenquelle des ersten Werts von Home Assistant.");
        _guestField = FormFields.Field("Gästenetz", _guest, field, "Braucht einen FRITZ!Box-Benutzer mit dem Recht „FRITZ!Box Einstellungen“.");
        _sizeField = FormFields.Field("Größe des Fensters (Breite × Höhe)", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _width, new TextBlock { Text = "×", VerticalAlignment = VerticalAlignment.Center }, _height } }, field);
        _shellField = FormFields.Field("Shell", _shell, field);
        _codeField = FormFields.Field("Skript", _code, field);
        _kind.SelectionChanged += (_, _) =>
        {
            var chosen = ConnectionOf();
            LoadConnections(chosen);
            ApplyKind();
            Changed?.Invoke(this, EventArgs.Empty);
        };
        _guest.SelectionChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        foreach (var box in new[] { _label, _target, _argument, _code })
        {
            box.TextChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        }

        _connection.SelectionChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        _remove.Click += (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty);
        _remove.IsVisible = isQuick;
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        head.Children.Add(FormFields.Field(isQuick ? "Art" : "Bei Klick", _kind, field));
        Grid.SetColumn(_remove, 1);
        _remove.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(_remove);
        var labelRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, IsVisible = isQuick };
        labelRow.Children.Add(_labelField);
        Grid.SetColumn(_iconField, 1);
        labelRow.Children.Add(_iconField);
        Child = new StackPanel { Children = { head, labelRow, _connectionField, _guestField, _targetField, _argumentField, _sizeField, _shellField, _codeField } };
        if (isQuick)
        {
            Padding = new Thickness(14, 10);
            CornerRadius = new CornerRadius(10);
            BorderThickness = new Thickness(1);
            this.Use(BorderBrushProperty, "Mat.Border").Use(BackgroundProperty, "Mat.Surface2");
        }

        Load(new WidgetAction { Kind = isQuick ? ActionKind.OpenUrl : ActionKind.ShowDetails });
    }

    /// <summary>Something the person typed or chose changed.</summary>
    public event EventHandler? Changed;

    /// <summary>"Entfernen" of a quick action.</summary>
    public event EventHandler? RemoveRequested;

    public ComboBox KindBox => _kind;

    public TextBox TargetBox => _target;

    public TextBox ArgumentBox => _argument;

    public TextBox CodeBox => _code;

    /// <summary>What a guest network action does: umschalten, ein, aus.</summary>
    public ComboBox GuestBox => _guest;

    public void Load(WidgetAction action)
    {
        var kinds = _isQuick ? QuickKinds : ClickKinds;
        _kind.SelectedIndex = Math.Max(0, Array.IndexOf(kinds, action.Kind));
        _label.Text = action.Label;
        _icon.Icon = action.Icon;
        _target.Text = action.Target;
        _argument.Text = action.Argument;
        _shell.SelectedIndex = (int)action.Shell;
        _code.Text = action.Code;
        _width.Value = action.Width;
        _height.Value = action.Height;
        var guest = Texts.GuestTargets.ToList().FindIndex(target => target.Target == action.Target);
        _guest.SelectedIndex = Math.Max(0, guest);
        LoadConnections(action.ConnectionId);
        ApplyKind();
    }

    /// <summary>The data sources the kind acts on (Home Assistant or FRITZ!Box), "the widget's" first.</summary>
    private void LoadConnections(Guid chosen)
    {
        var kind = Kind == ActionKind.FritzBoxGuestNetwork ? ConnectionKind.FritzBox : ConnectionKind.HomeAssistant;
        var choices = new[] { new ConnectionChoice(Guid.Empty, "Die des Widgets") }
            .Concat(Core.Business.ConnectionService.OfKind(kind).Select(connection => new ConnectionChoice(connection.Id, connection.Name))).ToList();
        _connection.ItemsSource = choices;
        _connection.SelectedItem = choices.FirstOrDefault(choice => choice.Id == chosen) ?? choices[0];
    }

    private Guid ConnectionOf() => _connection.SelectedItem is ConnectionChoice choice ? choice.Id : Guid.Empty;

    public WidgetAction Read() => new()
    {
        Kind = Kind,
        Label = _isQuick ? _label.Text ?? "" : "",
        Icon = _isQuick ? _icon.Icon : "",
        Target = Kind is ActionKind.OpenUrl or ActionKind.HomeAssistantService or ActionKind.OpenProgram or ActionKind.HomeAssistantDashboard ? _target.Text ?? ""
            : Kind == ActionKind.FritzBoxGuestNetwork ? Texts.GuestTargets[Math.Max(0, _guest.SelectedIndex)].Target : "",
        Argument = Kind is ActionKind.HomeAssistantService or ActionKind.OpenProgram or ActionKind.ToggleEntity ? _argument.Text ?? "" : "",
        Shell = Kind == ActionKind.RunScript ? (ScriptShell)Math.Max(0, _shell.SelectedIndex) : ScriptShell.PowerShell,
        Code = Kind == ActionKind.RunScript ? _code.Text ?? "" : "",
        ConnectionId = UsesConnection && _connection.SelectedItem is ConnectionChoice choice ? choice.Id : Guid.Empty,
        Width = Kind == ActionKind.HomeAssistantDashboard ? (int)(_width.Value ?? 480) : new WidgetAction().Width,
        Height = Kind == ActionKind.HomeAssistantDashboard ? (int)(_height.Value ?? 640) : new WidgetAction().Height,
    };

    private ActionKind Kind => (_isQuick ? QuickKinds : ClickKinds)[Math.Max(0, _kind.SelectedIndex)];

    private bool UsesConnection => Kind is ActionKind.HomeAssistantService or ActionKind.ToggleEntity or ActionKind.HomeAssistantDashboard or ActionKind.FritzBoxGuestNetwork;

    /// <summary>Only the fields the kind needs, with words that fit it.</summary>
    private void ApplyKind()
    {
        var kind = Kind;
        _targetField.IsVisible = kind is ActionKind.OpenUrl or ActionKind.HomeAssistantService or ActionKind.OpenProgram or ActionKind.HomeAssistantDashboard;
        _argumentField.IsVisible = kind is ActionKind.HomeAssistantService or ActionKind.OpenProgram or ActionKind.ToggleEntity;
        _connectionField.IsVisible = UsesConnection && (_connection.ItemsSource?.Cast<object>().Count() ?? 0) > 2;
        _connectionField.Label = kind == ActionKind.FritzBoxGuestNetwork ? "FRITZ!Box" : "Home Assistant";
        _connectionField.Hint = kind == ActionKind.FritzBoxGuestNetwork ? "Leer: die FRITZ!Box des ersten Werts der FRITZ!Box." : "Leer: die Datenquelle des ersten Werts von Home Assistant.";
        _guestField.IsVisible = kind == ActionKind.FritzBoxGuestNetwork;
        _sizeField.IsVisible = kind == ActionKind.HomeAssistantDashboard;
        _shellField.IsVisible = _codeField.IsVisible = kind == ActionKind.RunScript;
        (_targetField.Label, _target.Watermark, _targetField.Hint) = kind switch
        {
            ActionKind.HomeAssistantService => ("Dienst", "light.toggle", "Bereich.Dienst, z. B. light.turn_off, switch.toggle, scene.turn_on"),
            ActionKind.HomeAssistantDashboard => ("Dashboard", "lovelace/0 – leer: die Übersicht",
                "Der Pfad hinter der Adresse von Home Assistant (z. B. dashboard-wohnzimmer/0). Angemeldet wird mit dem Token der Datenquelle auf diesem Computer."),
            ActionKind.OpenProgram => ("Programm oder Datei", OperatingSystem.IsWindows() ? @"C:\Programme\…\programm.exe" : "Safari oder /Applications/….app", "Läuft erst, wenn es auf diesem Computer erlaubt ist."),
            _ => ("Adresse", "https://…", null),
        };
        (_argumentField.Label, _argument.Watermark, _argumentField.Hint) = kind switch
        {
            ActionKind.OpenProgram => ("Argumente", "optional", null),
            ActionKind.ToggleEntity => ("Entität", "leer: die des Widgets (z. B. light.kueche)", "Schaltet an ↔ aus; eine Szene oder ein Skript wird ausgeführt."),
            _ => ("Entität", "leer: die des Widgets – oder all für alle", null),
        };
    }

    /// <summary>A data source in a choice.</summary>
    private sealed record ConnectionChoice(Guid Id, string Name)
    {
        public override string ToString() => Name;
    }
}
