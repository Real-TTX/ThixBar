using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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

    public string Icon
    {
        get => SelectedItem as string ?? "";
        set => SelectedItem = WidgetIcons.Offered.Contains(value) ? value : "";
    }
}

/// <summary>A choice of a widget colour: a swatch in the colour (light or dark like the app) and its name.</summary>
internal sealed class ColorChoice : ComboBox
{
    public ColorChoice(string name)
    {
        ItemsSource = WidgetPalette.All;
        MinWidth = 150;
        ItemTemplate = new FuncDataTemplate<WidgetColor>((color, _) =>
        {
            var swatch = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
            swatch.AttachedToVisualTree += (_, _) => swatch.Background = WidgetPalette.Brush(color, WidgetPalette.IsDark(swatch));
            return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { swatch, new TextBlock { Text = Texts.ColorName(color), VerticalAlignment = VerticalAlignment.Center } } };
        });
        AutomationProperties.SetName(this, name);
    }

    protected override Type StyleKeyOverride => typeof(ComboBox);

    public WidgetColor Color
    {
        get => SelectedItem is WidgetColor color ? color : WidgetColor.Default;
        set => SelectedItem = value;
    }
}

/// <summary>
/// One action of a widget (the click, or a quick action of its window) – ONE code base for both: what it does, and only the fields that kind
/// needs (the address, the program and its arguments, the service and its entity, the script with its shell). A quick action also has a label and
/// an icon and can be removed.
/// </summary>
internal sealed class ActionEditor : Border
{
    private static readonly ActionKind[] ClickKinds = Enum.GetValues<ActionKind>();
    private static readonly ActionKind[] QuickKinds = [ActionKind.OpenUrl, ActionKind.RunScript, ActionKind.HomeAssistantService, ActionKind.OpenProgram, ActionKind.Refresh];

    private readonly bool _isQuick;
    private readonly ComboBox _kind = new() { MinWidth = 260 };
    private readonly TextBox _label = FormFields.TextBox("Beschriftung des Knopfs");
    private readonly IconChoice _icon = new();
    private readonly TextBox _target = FormFields.TextBox();
    private readonly TextBox _argument = FormFields.TextBox();
    private readonly ComboBox _shell = new() { ItemsSource = Enum.GetValues<ScriptShell>().Select(Texts.ShellName).ToList(), MinWidth = 260 };
    private readonly TextBox _code = new() { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, MinHeight = 80, MaxHeight = 200, FontFamily = MatTheme.MonoFont() };
    private readonly MatFormField _labelField;
    private readonly MatFormField _iconField;
    private readonly MatFormField _targetField;
    private readonly MatFormField _argumentField;
    private readonly MatFormField _shellField;
    private readonly MatFormField _codeField;
    private readonly Button _remove = PageLayout.Button("trash", "Entfernen");

    public ActionEditor(bool isQuick, string field)
    {
        _isQuick = isQuick;
        _kind.ItemsSource = (isQuick ? QuickKinds : ClickKinds).Select(Texts.ActionName).ToList();
        AutomationProperties.SetName(_kind, isQuick ? "Art der Schnellaktion" : "Bei Klick");
        _labelField = FormFields.Field("Beschriftung", _label, field);
        _iconField = FormFields.Field("Symbol", _icon, field);
        _targetField = FormFields.Field("Adresse", _target, field);
        _argumentField = FormFields.Field("Entität", _argument, field);
        _shellField = FormFields.Field("Shell", _shell, field);
        _codeField = FormFields.Field("Skript", _code, field);
        _kind.SelectionChanged += (_, _) =>
        {
            ApplyKind();
            Changed?.Invoke(this, EventArgs.Empty);
        };
        foreach (var box in new[] { _label, _target, _argument, _code })
        {
            box.TextChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        }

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
        Child = new StackPanel { Children = { head, labelRow, _targetField, _argumentField, _shellField, _codeField } };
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
        ApplyKind();
    }

    public WidgetAction Read() => new()
    {
        Kind = Kind,
        Label = _isQuick ? _label.Text ?? "" : "",
        Icon = _isQuick ? _icon.Icon : "",
        Target = Kind is ActionKind.OpenUrl or ActionKind.HomeAssistantService or ActionKind.OpenProgram ? _target.Text ?? "" : "",
        Argument = Kind is ActionKind.HomeAssistantService or ActionKind.OpenProgram ? _argument.Text ?? "" : "",
        Shell = Kind == ActionKind.RunScript ? (ScriptShell)Math.Max(0, _shell.SelectedIndex) : ScriptShell.PowerShell,
        Code = Kind == ActionKind.RunScript ? _code.Text ?? "" : "",
    };

    private ActionKind Kind => (_isQuick ? QuickKinds : ClickKinds)[Math.Max(0, _kind.SelectedIndex)];

    /// <summary>Only the fields the kind needs, with words that fit it.</summary>
    private void ApplyKind()
    {
        var kind = Kind;
        _targetField.IsVisible = kind is ActionKind.OpenUrl or ActionKind.HomeAssistantService or ActionKind.OpenProgram;
        _argumentField.IsVisible = kind is ActionKind.HomeAssistantService or ActionKind.OpenProgram;
        _shellField.IsVisible = _codeField.IsVisible = kind == ActionKind.RunScript;
        (_targetField.Label, _target.Watermark, _targetField.Hint) = kind switch
        {
            ActionKind.HomeAssistantService => ("Dienst", "light.toggle", "Bereich.Dienst, z. B. light.turn_off, switch.toggle, scene.turn_on"),
            ActionKind.OpenProgram => ("Programm oder Datei", OperatingSystem.IsWindows() ? @"C:\Programme\…\programm.exe" : "Safari oder /Applications/….app", "Läuft erst, wenn es auf diesem Computer erlaubt ist."),
            _ => ("Adresse", "https://…", null),
        };
        (_argumentField.Label, _argument.Watermark) = kind == ActionKind.OpenProgram ? ("Argumente", "optional") : ("Entität", "light.kueche – oder all für alle");
    }
}
