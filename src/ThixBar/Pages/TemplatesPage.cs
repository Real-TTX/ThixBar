using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Pages;

/// <summary>
/// "Vorlagen": the ready widgets to start from, as tiles – this computer, Home Assistant, UniFi, FRITZ!Box, web services, scripts – with the toolbar above
/// (search, category) and "Leeres Widget" below. A tile shows what the widget does, whether it needs a data source and how often it is in use;
/// "Anlegen" opens the widget form filled from it.
/// </summary>
public sealed class TemplatesPage : UserControl, IBarPage
{
    private readonly ListToolbar _toolbar = new(T("Vorlagen suchen", "Search templates"), new[] { T("Alle", "All") }.Concat(TemplateService.Categories).ToList());
    private readonly TilePanel _tiles = new() { MinTileWidth = 280, Spacing = 14 };
    private readonly InfoBar _message = new();
    private readonly TextBlock _count = new();
    private readonly Button _emptyButton = PageLayout.Button("plus", T("Leeres Widget", "Blank widget"));
    private IReadOnlyList<WidgetTemplate> _templates = [];

    public TemplatesPage()
    {
        this.Use(BackgroundProperty, "Mat.Surface");
        _toolbar.Changed += (_, _) => Show();
        _emptyButton.Click += (_, _) => Open(new WidgetInput { Name = "", Values = [new WidgetValue { Source = WidgetSource.System }], Look = new WidgetLook { Icon = "activity" } });
        var scroll = new ScrollViewer { Content = _tiles, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Content = PageLayout.List(T("Vorlagen", "Templates"),
            T("Fertige Widgets zum Anpassen: Werte dieses Computers, Home Assistant, UniFi, FRITZ!Box, Web-APIs und eigene Skripte. Eine Vorlage füllt das Formular – du änderst, was du willst.",
                "Ready-made widgets to adapt: values of this computer, Home Assistant, UniFi, FRITZ!Box, web APIs and your own scripts. A template fills in the form – you change what you like."),
            _toolbar, _message, scroll, new ActionBar { Children = { _emptyButton } }, _count);
        Refresh();
    }

    public ListToolbar Toolbar => _toolbar;

    public IReadOnlyList<Button> CreateButtons => _tiles.Children.OfType<Border>().Select(tile => tile.Tag).OfType<Button>().ToList();

    public IReadOnlyList<WidgetTemplate> Shown { get; private set; } = [];

    public void Refresh()
    {
        _templates = TemplateService.ForThisSystem();
        _emptyButton.IsEnabled = !AccessPolicy.IsConfigurationLocked;
        Show();
    }

    private void Show()
    {
        var category = _toolbar.FilterIndex > 0 ? TemplateService.Categories[_toolbar.FilterIndex - 1] : null;
        Shown = _templates.Where(template => (category is null || template.Category == category) && _toolbar.Matches(template.Name, template.Description, template.Category)).ToList();
        _tiles.Children.Clear();
        foreach (var template in Shown)
        {
            _tiles.Children.Add(Tile(template));
        }

        _count.Text = Shown.Count == _templates.Count
            ? Texts.Count(_templates.Count, "Vorlage", "template", "Vorlagen", "templates")
            : F("{0} von {1} Vorlagen", "{0} of {1} templates", Shown.Count, _templates.Count);
    }

    private Border Tile(WidgetTemplate template)
    {
        var icon = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(10), Child = new MatIcon { Icon = template.Icon, Size = 20 }.Use(MatIcon.ForegroundProperty, "Mat.AccentText") }
            .Use(Border.BackgroundProperty, "Mat.AccentSoft");
        var name = new TextBlock { Text = template.Name, FontWeight = FontWeight.SemiBold, FontSize = MatTokens.Type.FsMd, TextTrimming = TextTrimming.CharacterEllipsis };
        var category = new TextBlock { Text = template.Category, FontSize = MatTokens.Type.FsSm }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
        head.Children.Add(icon);
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, category } };
        Grid.SetColumn(title, 1);
        head.Children.Add(title);
        var description = new TextBlock { Text = template.Description, TextWrapping = TextWrapping.Wrap, FontSize = MatTokens.Type.FsSm, MinHeight = 54 }
            .Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var used = TemplateService.UsedBy(template.Id);
        var needs = template.NeedsConnection is { } kind
            ? ConnectionService.OfKind(kind).Count > 0
                ? F("nutzt eine {0}-Datenquelle", "uses a {0} data source", Texts.ConnectionKindName(kind))
                : F("braucht eine {0}-Datenquelle", "needs a {0} data source", Texts.ConnectionKindName(kind))
            : template.Widget.Platforms != WidgetPlatforms.All ? Texts.PlatformName(template.Widget.Platforms) : T("ohne Einrichtung", "no setup");
        var facts = new TextBlock { Text = used > 0 ? F("{0} · {1}× in Verwendung", "{0} · in use {1}×", needs, used) : needs, FontSize = MatTokens.Type.FsXs, TextWrapping = TextWrapping.Wrap }
            .Use(TextBlock.ForegroundProperty, "Mat.TextFaint");
        var create = PageLayout.Primary("plus", T("Anlegen", "Create"));
        create.IsEnabled = !AccessPolicy.IsConfigurationLocked;
        create.HorizontalAlignment = HorizontalAlignment.Left;
        create.Click += (_, _) => Open(TemplateService.InputFor(template));
        Avalonia.Automation.AutomationProperties.SetName(create, F("{0} anlegen", "Create {0}", template.Name));
        return new Border
        {
            Padding = new Thickness(16, 14),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Tag = create,
            Child = new StackPanel { Spacing = 10, Children = { head, description, facts, create } },
        }.Use(Border.BackgroundProperty, "Mat.Surface2").Use(Border.BorderBrushProperty, "Mat.Border");
    }

    private void Open(WidgetInput input)
    {
        if (Ui.WindowOf(this) is MainWindow window)
        {
            window.ShowNewWidget(input);
        }
    }
}
