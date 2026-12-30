using System.Text.RegularExpressions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatDesktop;
using ThixBar.Core.Business;
using ThixBar.Core.Models;
using ThixBar.Pages;
using static ThixBar.Tests.UiLoop;

namespace ThixBar.Tests;

/// <summary>The tests that switch the language of the process run alone: every other test reads the German texts.</summary>
[CollectionDefinition(nameof(LanguageCollection), DisableParallelization = true)]
public sealed class LanguageCollection;

/// <summary>
/// ThixBar in English (MatDesign docs/LANGUAGES.md, section 6): every page, tab and form of the main window, the form of every sample widget and of every template, the forms
/// of the data sources, the window and the menu of every widget, the entity picker and the tray menu, opened with the sample data, show no German text: no ä, ö, ü or ß and
/// none of the German words of <see cref="GermanWord"/>. The texts read are what a person reads or hears: the text of a text block, the content and header of a control, a
/// watermark, a tooltip, the name for a screen reader, the title, description, label and hint of MatDesktop's rows and fields. What the person named (widgets, values, data
/// sources) and what Home Assistant answers (the names of entities and rooms) is data and stays as it is: <see cref="IsData"/>.
/// </summary>
[Collection(nameof(LanguageCollection))]
public sealed partial class LanguageTests : IDisposable
{
    /// <summary>Texts that are German on purpose: the name of a language in itself.</summary>
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "Deutsch" };

    private readonly TestData _data;

    public LanguageTests()
    {
        // English before the test data, so what the fresh data folder makes is made in the language of the program
        App.ApplyLanguage("en");
        _data = new TestData();
    }

    public void Dispose()
    {
        App.ApplyLanguage("de");
        _data.Dispose();
    }

    [GeneratedRegex(@"[äöüÄÖÜß]|\b(?:und|oder|nicht|kein|keine|keinen|mit|ohne|für|bei|auf|von|vom|zum|zur|der|die|das|den|dem|des|ist|sind|wird|werden|alle|Wert|Werte|Datenquelle|Datenquellen|Vorlage|Vorlagen|Darstellung|Leiste|Taskleiste|Skript|Uhr|Raum|Räume|Entität|Einstellungen|Speichern|Zurück|Abbrechen|Ordner|Datei|Dateien|Neu|Strg|Anmelden|Trennen|Verbindung|Verbindungen|Aktualisieren|Pausieren|Fortsetzen|Ausblenden|Anzeigen|Einheit|Schwelle|Breite|Farbe|Gästenetz|Leitung|Laufwerk|Akku|Netz|Bezug|Einspeisung|Ertrag|Autarkie|Heute|Gestern|aus)\b")]
    private static partial Regex GermanWord();

    [AvaloniaFact]
    public void Every_page_form_and_window_speak_english()
    {
        Assert.False(MatLanguage.IsGerman);
        SampleData.Create();
        var data = DataTexts(_data);
        var found = new SortedSet<string>(StringComparer.Ordinal);

        void Look(Window window, string where, bool longer = false)
        {
            Settle(window, longer);
            foreach (var text in TextsOf(window))
            {
                if (!Allowed.Contains(text) && !IsData(text, data) && GermanWord().IsMatch(text))
                {
                    found.Add($"{where}: {text}");
                }
            }
        }

        var window = Open();
        window.ShowWidgets();
        Look(window, "Widgets", longer: true);
        foreach (var widget in WidgetService.List())
        {
            window.ShowWidget(widget.Id);
            LookAtTabs(window, window.WidgetsPage.Form.Tabs, $"Widget {widget.Name}", Look);
        }

        foreach (var template in TemplateService.ForThisSystem())
        {
            window.ShowNewWidget(TemplateService.InputFor(template));
            LookAtTabs(window, window.WidgetsPage.Form.Tabs, $"Template {template.Id}", Look);
        }

        window.ShowTemplates();
        Look(window, "Templates");
        window.ShowConnections();
        Look(window, "Data sources");
        foreach (var kind in Enum.GetValues<ConnectionKind>())
        {
            window.ShowNewConnection(kind);
            LookAtTabs(window, window.ConnectionsPage.Form.Tabs, $"New data source {kind}", Look);
        }

        foreach (var connection in ConnectionService.List())
        {
            window.ShowConnections();
            window.ConnectionsPage.ShowEdit(connection);
            LookAtTabs(window, window.ConnectionsPage.Form.Tabs, $"Data source {connection.Name}", Look);
        }

        window.ShowBar();
        Look(window, "Display");
        window.ShowSettings(SettingsPage.GeneralTab);
        var settings = Assert.IsType<SettingsPage>(window.CurrentPage);
        LookAtTabs(window, settings.Tabs, "Settings", Look);
        window.ShowAbout();
        Look(window, "About");
        window.Close();

        SampleData.UseReadings();
        foreach (var widget in WidgetService.List())
        {
            var popup = new Bar.WidgetWindow(widget.Id);
            popup.Show();
            Look(popup, $"Window of {widget.Name}", longer: true);
            popup.CloseOnce();

            var menu = new Bar.WidgetMenuWindow(widget.Id, () => { });
            menu.Show();
            Look(menu, $"Menu of {widget.Name}");
            menu.Close();
        }

        var home = ConnectionService.OfKind(ConnectionKind.HomeAssistant).First();
        var picker = new Dialogs.EntityPickerDialog(home.Id, SampleData.Catalog(), Dialogs.EntityPickerMode.One, []);
        picker.Show();
        Look(picker, "Entity picker", longer: true);
        picker.Close();

        using (var tray = new Tray.TrayIcon(App.Instance))
        {
            foreach (var entry in tray.Menu.Build())
            {
                if (entry.Text is { Length: > 0 } text && !Allowed.Contains(text) && !IsData(text, data) && GermanWord().IsMatch(text))
                {
                    found.Add($"Tray: {text}");
                }
            }
        }

        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    [AvaloniaFact]
    public void The_setting_row_offers_the_system_deutsch_and_english_in_english()
    {
        var page = new SettingsPage();
        var row = page.FindControl<MatLanguageRow>("LanguageRow")!;
        Assert.Equal(["Deutsch", "English"], row.Choice.Items.OfType<MatLanguageChoice>().Skip(1).Select(choice => choice.Label));
        Assert.StartsWith("Like the system", row.Choice.Items.OfType<MatLanguageChoice>().First().Label, StringComparison.Ordinal);
    }

    private static void LookAtTabs(Window window, TabControl tabs, string where, Action<Window, string, bool> look)
    {
        for (var index = 0; index < tabs.ItemCount; index++)
        {
            if (tabs.Items[index] is TabItem { IsVisible: false })
            {
                continue;
            }

            tabs.SelectedIndex = index;
            look(window, $"{where}, tab {index}", true);
        }
    }

    /// <summary>
    /// What the person named and what the sources answer: the widgets with their values (names, labels, units, formats), the data sources, the sample catalog of Home Assistant
    /// and the entities and rooms of the fake Home Assistant of the tests (German names such as "Küche": what a Home Assistant in Germany answers).
    /// </summary>
    private static HashSet<string> DataTexts(TestData testData)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? part)
        {
            if (string.IsNullOrWhiteSpace(part))
            {
                return;
            }

            words.Add(part);
            foreach (var piece in part.Split('/', ' ', '.', '-', '_', ',', '(', ')'))
            {
                if (piece.Length > 1)
                {
                    words.Add(piece);
                }
            }
        }

        foreach (var widget in WidgetService.List())
        {
            Add(widget.Name);
            foreach (var value in widget.Values)
            {
                Add(value.Label);
                Add(value.Look.Unit);
                Add(value.Look.Format);
            }
        }

        foreach (var connection in ConnectionService.List())
        {
            Add(connection.Name);
        }

        var catalog = SampleData.Catalog();
        foreach (var entity in catalog.Entities)
        {
            Add(entity.Name);
        }

        foreach (var room in catalog.Rooms)
        {
            Add(room.Name);
        }

        foreach (var (_, state) in testData.Server.States)
        {
            Add(state.Name);
        }

        foreach (var (room, _) in testData.Server.Areas)
        {
            Add(room);
        }

        return words;
    }

    private static bool IsData(string text, HashSet<string> data) =>
        data.Contains(text) || GermanWord().Matches(text).All(match => data.Any(word => word.Contains(match.Value, StringComparison.Ordinal) && text.Contains(word, StringComparison.Ordinal)));

    private static MainWindow Open()
    {
        SettingsService.Remember(settings => settings with { WindowWidth = 1180, WindowHeight = 820 });
        var window = new MainWindow { Width = 1180, Height = 820 };
        window.ShowFromTray();
        Settle(window, waitLonger: true);
        return window;
    }

    private static void Settle(Window window, bool waitLonger = false)
    {
        for (var round = 0; round < (waitLonger ? 20 : 6); round++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            RunFor(TimeSpan.FromMilliseconds(waitLonger ? 25 : 10));
        }

        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>What a person reads or hears in a window, as it is drawn now.</summary>
    private static IEnumerable<string> TextsOf(Window window)
    {
        var controls = window.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible)
            .Concat(window.GetLogicalDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible))
            .Distinct();
        foreach (var control in controls)
        {
            foreach (var text in TextsOf(control))
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    yield return text.Trim();
                }
            }
        }
    }

    private static IEnumerable<string?> TextsOf(Control control)
    {
        yield return AutomationProperties.GetName(control);
        yield return ToolTip.GetTip(control) as string;
        switch (control)
        {
            case TextBlock block:
                yield return block.Text;
                break;
            case TextBox box:
                yield return box.Watermark;
                break;
            case MatSettingRow row:
                yield return row.Title;
                yield return row.Description;
                break;
            case MatFormField field:
                yield return field.Label;
                yield return field.Hint;
                break;
            case Avalonia.Controls.Primitives.HeaderedContentControl headered:
                yield return headered.Header as string;
                yield return headered.Content as string;
                break;
            case ContentControl content:
                yield return content.Content as string;
                break;
        }
    }
}
