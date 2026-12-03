using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MatDesktop;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;
using ThixBar.Controls;
using ThixBar.Pages;

[assembly: AvaloniaTestApplication(typeof(ThixBar.Tests.UiTestApp))]

namespace ThixBar.Tests;

/// <summary>The real app (App.axaml, themes, pages) rendered headless with Skia: real pixels, no screen needed.</summary>
public static class UiTestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>
/// The main window driven like a user would (a widget from a template, the fields of its source, a script tested and allowed, a data source made
/// and tested, the window and the menu of a widget, the bar and its clicks, the page Darstellung, the sections and their keys) and screenshots of every page in light and dark (set THIXBAR_SCREENSHOTS to a folder to
/// keep them; docs/images has the ones of the README, from the snapshot command).
/// </summary>
public sealed class UiTests
{
    private static readonly string? ShotFolder = Environment.GetEnvironmentVariable("THIXBAR_SCREENSHOTS");

    [AvaloniaFact]
    public void A_widget_is_made_from_a_template_shows_its_value_in_the_form_and_lands_in_the_list_and_the_bar()
    {
        using var data = new TestData();
        var window = Open();
        window.KeyPressQwerty(PhysicalKey.Digit2, CommandModifier);
        Settle(window, waitLonger: true);
        var templates = Assert.IsType<TemplatesPage>(window.CurrentPage);
        Save(window, "templates");
        var create = templates.CreateButtons.Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == "CPU-Last anlegen");
        create.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window, waitLonger: true);

        var page = Assert.IsType<WidgetsPage>(window.CurrentPage);
        var form = page.Form;
        Assert.Same(form, page.Content);
        Assert.Equal("CPU-Last", form.NameBox.Text);
        // buttons with icon and words carry the words as their name (screen readers, UI Automation)
        Assert.Equal("Speichern", Avalonia.Automation.AutomationProperties.GetName(form.SaveButton));
        Assert.Equal("Jetzt testen", Avalonia.Automation.AutomationProperties.GetName(form.TestButton));
        WaitUntil(window, () => form.PreviewState.StartsWith("Gelesen um", StringComparison.Ordinal));
        Assert.Equal("CPU 23 %", form.Preview.WindowsStrip.Chips.Single().Text);
        Save(window, "widget-new");

        // the look changes the preview at once, without asking the source again
        var programs = data.Programs.Count;
        form.LabelBox.Text = "Prozessor";
        WaitUntil(window, () => form.Preview.WindowsStrip.Chips.Single().Text == "Prozessor 23 %");
        Assert.Equal(programs, data.Programs.Count);

        form.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window, waitLonger: true);
        Assert.NotSame(form, page.Content);
        Assert.Equal("Das Widget „CPU-Last“ ist gespeichert.", page.Message.Text);
        var saved = Assert.IsType<Widget>(Assert.Single(page.Table.Items));
        Assert.Equal(("cpu-load", "Prozessor"), (saved.TemplateId, saved.Look.Label));

        // the engine reads it, the bar (and the list) show it
        WidgetEngine.Start();
        var strip = new Bar.BarStrip();
        var host = new Window { Content = strip, Width = 600, Height = 60 };
        host.Show();
        WaitUntil(host, () => strip.Chips.Count == 1 && strip.Chips[0].Text == "Prozessor 23 %");
        Assert.Equal("Prozessor 23 %", strip.Chips.Single().Text);
        host.Close();
        WidgetEngine.Stop();
        window.Close();
    }

    [AvaloniaFact]
    public void The_widget_form_shows_only_the_fields_of_its_source_and_errors_at_their_field_on_their_tab()
    {
        using var data = new TestData();
        var window = Open();
        window.ShowNewWidget(new WidgetInput { Name = "Neu" });
        Settle(window, waitLonger: true);
        var form = window.WidgetsPage.Form;
        form.Tabs.SelectedIndex = 1;
        form.SourceBox.SelectedIndex = (int)WidgetSource.HomeAssistant;
        Settle(window);
        Assert.True(IsShown(form, "Entities"));
        Assert.False(IsShown(form, "Script"));
        Assert.False(IsShown(form, "Domain"));

        form.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window, waitLonger: true);
        Assert.Equal(1, form.Tabs.SelectedIndex);
        Assert.Equal("Bitte eine Home-Assistant-Datenquelle wählen (oder unter „Datenquellen“ anlegen).", FieldError(form, "Connection"));

        form.SourceBox.SelectedIndex = (int)WidgetSource.Script;
        Settle(window);
        Assert.True(IsShown(form, "Script"));
        Assert.False(IsShown(form, "Entities"));
        form.SourceBox.SelectedIndex = (int)WidgetSource.System;
        form.MetricBox.SelectedIndex = (int)SystemMetric.Disk;
        Settle(window);
        Assert.True(IsShown(form, "Target"));
        form.MetricBox.SelectedIndex = (int)SystemMetric.CpuLoad;
        Settle(window);
        Assert.False(IsShown(form, "Target"));
        Save(window, "widget-form");
        window.Close();
    }

    [AvaloniaFact]
    public void A_script_is_tested_as_it_is_written_and_a_script_from_another_device_is_allowed_in_the_form()
    {
        using var data = new TestData();
        data.ProgramAnswer = (_, _) => new ProcessResult(0, "Build OK", "");
        var window = Open();
        window.ShowNewWidget(new WidgetInput { Name = "Build", Source = WidgetSource.Script });
        Settle(window, waitLonger: true);
        var form = window.WidgetsPage.Form;
        form.ScriptBox.Text = "Get-Build";
        Wait(window, form.TestAsync());
        Assert.EndsWith("· Build OK", form.PreviewState, StringComparison.Ordinal);
        Assert.Equal("Build OK", form.Preview.MacStrip.Chips.Single().Text);

        // from another device: not trusted here – the form offers to allow it
        var foreign = new Widget { Name = "Fremd", Source = WidgetSource.Script, Script = new() { Code = "Get-Secret" }, CreateDate = AppClock.UtcNow, UpdateDate = AppClock.UtcNow };
        BarStore.Save(foreign, SyncState.Synced);
        window.ShowWidget(foreign.Id);
        Settle(window, waitLonger: true);
        form.Tabs.SelectedIndex = 1;
        Settle(window);
        Assert.True(form.TrustButton.IsVisible);
        form.TrustButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.True(ScriptTrust.IsTrusted(WidgetService.Get(foreign.Id)!));
        Assert.False(form.TrustButton.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void A_data_source_is_made_and_tested_on_its_page_and_its_secret_is_never_shown_again()
    {
        using var data = new TestData();
        var window = Open();
        window.ShowNewConnection(ConnectionKind.UniFi);
        Settle(window, waitLonger: true);
        var form = window.ConnectionsPage.Form;
        form.NameBox.Text = "UDM Pro";
        form.UrlBox.Text = "https://unifi.test";
        form.UserNameBox.Text = FakeServer.UniFiUser;
        form.SecretBox.Text = FakeServer.UniFiPassword;
        Wait(window, form.TestAsync());
        Assert.Equal("Verbunden mit UniFi Network · Standort default · 4 Bereiche · WAN ok", form.Message.Text);
        Save(window, "connection");
        form.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window, waitLonger: true);
        var connection = Assert.IsType<Connection>(Assert.Single(window.ConnectionsPage.Table.Items));
        Assert.Equal(("UDM Pro", true), (connection.Name, connection.HasSecret));

        window.ConnectionsPage.ShowEdit(connection);
        Settle(window);
        Assert.Equal("", form.SecretBox.Text);
        Assert.Equal("gespeichert – leer lassen, um ihn zu behalten", form.SecretBox.Watermark);
        form.NameBox.Text = "";
        form.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window, waitLonger: true);
        Assert.Equal("Bitte einen Namen für die Datenquelle angeben.", FieldError(form, "Name"));
        window.Close();
    }

    [AvaloniaFact]
    public void The_window_of_a_widget_shows_values_curve_and_details_and_runs_its_quick_actions()
    {
        using var data = new TestData();
        SampleData.Create();
        var wan = WidgetService.List().Single(widget => widget.TemplateId == "unifi-wan");
        var popup = new Bar.WidgetWindow(wan.Id);
        popup.Show();
        Settle(popup, waitLonger: true);
        Assert.Contains("↓ 124,6 Mbit/s", popup.ValueText, StringComparison.Ordinal);
        Assert.Contains("↑ 23,8 Mbit/s", popup.ValueText, StringComparison.Ordinal);
        Assert.Equal(40, popup.Chart.Points.Count);
        Save(popup, "widget-window");
        var open = popup.QuickActionButtons.Single(button => button.Content is IconLabel { Text: "UniFi öffnen" });
        open.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        WaitUntil(popup, () => data.Actions.Count > 0);
        Assert.Equal(("open", "https://192.168.1.1/"), data.Actions.Single());
        popup.CloseOnce();

        var menu = new Bar.WidgetMenuWindow(wan.Id, () => { });
        menu.Show();
        Settle(menu);
        Assert.Contains(menu.Items, item => item.Content is IconLabel { Text: "Auf diesem Computer ausblenden" });
        menu.Items.Single(item => item.Content is IconLabel { Text: "Nach links" }).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(1, WidgetService.List().ToList().FindIndex(widget => widget.Id == wan.Id));
    }

    [AvaloniaFact]
    public void The_bar_shows_the_widgets_in_their_colours_and_a_click_or_a_right_click_reaches_its_widget()
    {
        using var data = new TestData();
        SampleData.Create();
        var strip = new Bar.BarStrip { Dark = true };
        var host = new Window { Content = strip, Width = 1200, Height = 60 };
        host.Show();
        Settle(host, waitLonger: true);
        Assert.Equal(6, strip.Chips.Count);
        Assert.Equal(["CPU 52°C", "RAM 68 %", "↓ 124,6 Mbit/s ↑ 23,8 Mbit/s", "Build OK", "8 Lichter an", "1,42 kW"], strip.Chips.Select(chip => chip.Text));
        var clicked = new List<string>();
        strip.ChipClicked += (_, chip) => clicked.Add("left " + chip.Widget!.Name);
        strip.ChipMenuRequested += (_, chip) => clicked.Add("right " + chip.Widget!.Name);
        var wan = strip.Chips[2];
        var center = wan.TranslatePoint(new Point(wan.Bounds.Width / 2, wan.Bounds.Height / 2), host)!.Value;
        host.MouseDown(center, MouseButton.Left);
        host.MouseUp(center, MouseButton.Left);
        host.MouseDown(center, MouseButton.Right);
        host.MouseUp(center, MouseButton.Right);
        Settle(host);
        Assert.Equal(["left UniFi WAN-Bandbreite", "right UniFi WAN-Bandbreite"], clicked);
        Save(host, "bar");

        // hidden on this computer: gone from the bar
        WidgetService.SetHiddenHere(wan.Widget!.Id, true);
        SampleData.UseReadings();
        Settle(host, waitLonger: true);
        Assert.Equal(5, strip.Chips.Count);
        host.Close();
    }

    [AvaloniaFact]
    public void The_page_Darstellung_changes_the_bar_and_its_preview_at_once()
    {
        using var data = new TestData();
        SampleData.Create();
        var window = Open();
        window.KeyPressQwerty(PhysicalKey.Digit4, CommandModifier);
        Settle(window, waitLonger: true);
        var page = Assert.IsType<BarPage>(window.CurrentPage);
        Assert.Equal(6, page.Preview.WindowsStrip.Chips.Count);
        page.StyleBox.SelectedIndex = (int)WidgetStyle.Plain;
        page.FontSizeSlider.Value = 14;
        Settle(window, waitLonger: true);
        Assert.Equal((WidgetStyle.Plain, 14.0), (SettingsService.Get().Style, SettingsService.Get().FontSize));
        Assert.Equal(new Thickness(0), page.Preview.WindowsStrip.Chips[0].BorderThickness);
        Save(window, "bar-page");
        window.Close();
    }

    [AvaloniaFact]
    public void Every_page_renders_in_light_and_dark_and_the_keys_switch_the_sections()
    {
        using var data = new TestData();
        SampleData.Create();
        foreach (var theme in new[] { Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark })
        {
            Application.Current!.RequestedThemeVariant = theme;
            var window = Open();
            Assert.IsType<WidgetsPage>(window.CurrentPage);
            Assert.Equal("6 Widgets aktiv", window.StatusLine);
            Save(window, $"widgets-{theme}");
            var pages = new (PhysicalKey Key, Type Page, string Name)[]
            {
                (PhysicalKey.Digit2, typeof(TemplatesPage), "templates"),
                (PhysicalKey.Digit3, typeof(ConnectionsPage), "connections"),
                (PhysicalKey.Digit4, typeof(BarPage), "bar"),
                (PhysicalKey.Comma, typeof(SettingsPage), "settings"),
                (PhysicalKey.Digit1, typeof(WidgetsPage), "widgets-again"),
            };
            foreach (var (key, page, name) in pages)
            {
                window.KeyPressQwerty(key, CommandModifier);
                Settle(window, waitLonger: true);
                Assert.IsType(page, window.CurrentPage);
                Save(window, $"{name}-{theme}");
            }

            Assert.Equal(7, window.WidgetsPage.Table.Items.Count);
            Assert.Equal(3, window.ConnectionsPage.Table.Items.Count);
            window.PauseButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Settle(window);
            Assert.Equal("Pausiert – fortsetzen", window.StatusLine);
            window.PauseButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            window.KeyPressQwerty(PhysicalKey.B, CommandModifier);
            Settle(window);
            Assert.True(window.IsSidebarCollapsed);
            window.KeyPressQwerty(PhysicalKey.B, CommandModifier);
            window.Close();
        }

        Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
    }

    [AvaloniaFact]
    public void The_snapshot_draws_every_window_in_light_and_dark_at_its_natural_size()
    {
        using var data = new TestData();
        var folder = Path.Combine(data.Folder, "snapshot");
        var report = Snapshot.Render(folder);

        // Every picture is written – only the setup assistant is left out where it does not exist (macOS).
        Assert.Equal(Snapshot.FileNames.Order(), report.Written.Concat(report.Skipped.Select(skipped => skipped.File)).Order());
        Assert.All(report.Skipped, skipped => Assert.StartsWith("setup-", skipped.File));
        if (OperatingSystem.IsWindows())
        {
            Assert.Empty(report.Skipped);
        }

        foreach (var name in report.Written)
        {
            Assert.True(new FileInfo(Path.Combine(folder, name)).Length > 0, name);
        }

        // 1x, the size the windows have on screen
        Assert.Equal((1180, 820), PictureSize(folder, "main-widgets-dark.png"));
        Assert.Contains("widget-window-light.png", report.Written);
        Assert.Equal((64, 64), PictureSize(folder, "tray-icon-windows.png"));

        // Clock, version and computer name run and read as before.
        Assert.Null(AppClock.Pinned);
        Assert.NotEqual(Snapshot.Version, AppInfo.Version);
    }

    [AvaloniaFact]
    public void The_word_mark_reads_ThixBar_in_the_title_bar_on_About_and_in_the_setup()
    {
        // "Thix" and the name in the accent: one word mark everywhere (no name of another app left over from a template)
        using var data = new TestData();
        var window = Open();
        Assert.Equal(["ThixBar"], WordMarks(window));
        window.ShowAbout();
        Settle(window);
        Assert.Equal(["ThixBar", "ThixBar"], WordMarks(window));
        window.Close();

        if (OperatingSystem.IsWindows())
        {
            var setup = Setup.ThixBarSetup.Create(false, false, AppInfo.Version, @"C:\Users\Anna\AppData\Local\Programs\ThixBar", _ => Task.CompletedTask);
            setup.Show();
            Settle(setup);
            Assert.Equal(["ThixBar"], WordMarks(setup));
            setup.Close();
        }
    }

    /// <summary>The texts of the word marks of a window: text blocks whose first run is "Thix".</summary>
    private static List<string> WordMarks(Window window) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<TextBlock>()
            .Where(text => text.Inlines?.OfType<Avalonia.Controls.Documents.Run>().FirstOrDefault()?.Text == "Thix")
            .Select(text => string.Concat(text.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text)))
            .ToList();

    [AvaloniaFact]
    public void The_version_reads_the_same_everywhere()
    {
        using var data = new TestData();
        var expected = MatVersion.Format(AppInfo.Version, AppInfo.Channel);
        Assert.Matches(@"^Version \S+ · (release|nightly|local)$", expected);

        // SETUP-07: at the foot of the menu (it opens About), in About and in the footer of the setup.
        var window = Open();
        Assert.Equal(expected, window.Sidebar.VersionText);
        window.VersionButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.Equal(expected, Assert.IsType<AboutPage>(window.CurrentPage).VersionText.Text);
        window.Close();

        if (OperatingSystem.IsWindows())
        {
            foreach (var (uninstall, update) in new[] { (false, false), (false, true), (true, false) })
            {
                var setup = Setup.ThixBarSetup.Create(uninstall, update, AppInfo.Version, @"C:\Users\Anna\AppData\Local\Programs\ThixBar", _ => Task.CompletedTask);
                Assert.Equal(expected, setup.VersionText.Text);
            }
        }
    }

    [AvaloniaFact]
    public void The_tray_menu_has_the_order_of_every_tray()
    {
        using var data = new TestData();
        SampleData.Create();
        using var tray = new Tray.TrayIcon(App.Instance);
        var roles = tray.Menu.Build().Select(entry => entry.Role).ToList();

        // TRAY-01: name and version, the state, Open, ThixBar's own items, Settings and the log folder, Quit last; no Uninstall.
        Assert.Equal(
            [MatTrayRole.Title, MatTrayRole.State, MatTrayRole.Separator, MatTrayRole.Open, MatTrayRole.Separator],
            roles.Take(5));
        Assert.Equal([MatTrayRole.Settings, MatTrayRole.LogFolder, MatTrayRole.Separator, MatTrayRole.Quit], roles.TakeLast(4));
        var entries = tray.Menu.Build();
        Assert.Equal($"ThixBar {AppInfo.Version}", entries[0].Text);
        Assert.Equal("ThixBar öffnen", entries[3].Text);
        Assert.Contains(entries, entry => entry.Role == MatTrayRole.Own && entry.Text == "UniFi WAN-Bandbreite: ↓ 124,6 Mbit/s ↑ 23,8 Mbit/s");
        Assert.Contains(entries, entry => entry.Role == MatTrayRole.Own && entry.Text == "Widgets ausblenden");
        Assert.Contains(entries, entry => entry.Role == MatTrayRole.Own && entry.Text == "Pausieren");
        Assert.Contains(entries, entry => entry.Role == MatTrayRole.Own && entry.Text == "Neues Widget …");
        Assert.Equal(MatState.Running, Tray.TrayIcon.State);
        Assert.Equal("Beenden", entries[^1].Text);

        // paused: the state waits, the item says "Fortsetzen"
        WidgetEngine.SetPaused(true);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(MatState.Waiting, Tray.TrayIcon.State);
        Assert.Contains(tray.Menu.Build(), entry => entry.Text == "Fortsetzen");
        WidgetEngine.SetPaused(false);

        // An update waiting adds "Update installieren …" before the separator above Quit.
        tray.SetUpdateAvailable(true);
        Assert.Equal(MatTrayRole.InstallUpdate, tray.Menu.Build()[^3].Role);
    }

    /// <summary>Whether the form field of that name is on the screen (its panel and itself visible).</summary>
    private static bool IsShown(Control root, string field) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<MatFormField>()
            .Where(candidate => FormErrors.GetField(candidate) == field)
            .Any(candidate => candidate.IsEffectivelyVisible);

    [Fact]
    public void No_window_writes_a_colour_of_its_own()
    {
        // DESK-02: every colour of the chrome comes from MatDesktop's theme; the one value ThixBar gives is its accent (App.Accent).
        var source = Path.Combine(Repository.Root, "src", "ThixBar");
        var files = Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".axaml", StringComparison.Ordinal))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}MatDesktop{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        var literal = new System.Text.RegularExpressions.Regex(@"#[0-9A-Fa-f]{6}\b|#[0-9A-Fa-f]{8}\b|\bColor\.(Parse|FromRgb|FromArgb)|\bColors\.\w+|\bBrushes\.\w+");
        var findings = files
            .SelectMany(file => File.ReadAllLines(file).Select((line, index) => (file, line, index)))
            .Where(item => literal.IsMatch(item.line) && !item.line.Contains("public const string Accent", StringComparison.Ordinal))
            .Select(item => $"{Path.GetRelativePath(source, item.file)}:{item.index + 1}: {item.line.Trim()}")
            .ToList();
        Assert.Empty(findings);
    }

    [Fact]
    public void The_copy_of_MatDesktop_is_unchanged()
    {
        // MatDesktop is copied from MatDesign (node tools/matdesktop-copy.js src/ThixBar there) and never edited here: every
        // file matches the hash its manifest names.
        var folder = Path.Combine(Repository.Root, "src", "ThixBar", "MatDesktop");
        var lines = File.ReadAllLines(Path.Combine(folder, "matdesktop.version"));
        Assert.StartsWith("MatDesktop ", lines[0]);
        foreach (var line in lines.Skip(1).Where(line => line.Length > 0))
        {
            var (hash, file) = (line[..64], line[66..]);
            var text = File.ReadAllText(Path.Combine(folder, file)).Replace("\r\n", "\n", StringComparison.Ordinal);
            var actual = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
            Assert.True(hash == actual, $"MatDesktop/{file} was changed: copy it again from MatDesign instead of editing it");
        }
    }

    [Fact]
    public void The_copy_of_the_MatCloud_contract_is_unchanged()
    {
        // The contract of MatCloud is copied from there (node ../MatCloud/tools/contract-copy.js src/ThixBar.Core) and never edited here:
        // every file matches the hash its manifest names (SHA-256 of the text with LF line ends, the header line included), and the folder
        // has no file the manifest does not name.
        var folder = Path.Combine(Repository.Root, "src", "ThixBar.Core", "MatCloud");
        var lines = File.ReadAllLines(Path.Combine(folder, "matcloud.version"));
        Assert.StartsWith("MatCloud.Contract ", lines[0]);
        var listed = new List<string>();
        foreach (var line in lines.Skip(1).Where(line => line.Length > 0))
        {
            var (hash, file) = (line[..64], line[66..]);
            listed.Add(file);
            var text = File.ReadAllText(Path.Combine(folder, file)).Replace("\r\n", "\n", StringComparison.Ordinal);
            Assert.StartsWith("// MatCloud.Contract ", text);
            var actual = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
            Assert.True(hash == actual, $"MatCloud/{file} was changed: copy the contract again from MatCloud instead of editing it");
        }

        var present = Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'));
        Assert.Equal(listed.Order(), present.Order());
    }

    private static string? FieldError(Control root, string field) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<MatFormField>()
            .First(candidate => FormErrors.GetField(candidate) == field).Error;

    private static (int Width, int Height) PictureSize(string folder, string name)
    {
        using var codec = SkiaSharp.SKCodec.Create(Path.Combine(folder, name));
        return (codec.Info.Width, codec.Info.Height);
    }

    private static RawInputModifiers CommandModifier => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static MainWindow Open(double width = 1180, double height = 820)
    {
        SettingsService.Remember(settings => settings with { WindowWidth = width, WindowHeight = height });
        var window = new MainWindow { Width = width, Height = height };
        window.ShowFromTray();
        window.Width = width;
        window.Height = height;
        Settle(window);
        return window;
    }

    /// <summary>Waits for a task of the UI thread while the dispatcher runs (its continuations come back here), at most a minute.</summary>
    private static void Wait(Window window, Task task)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && watch.Elapsed < TimeSpan.FromMinutes(1))
        {
            Settle(window);
        }

        task.GetAwaiter().GetResult();
        Settle(window);
    }

    /// <summary>Runs the dispatcher until the condition holds (background work), at most half a minute.</summary>
    private static void WaitUntil(Window window, Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(30))
        {
            Settle(window);
        }
    }

    private static void Settle(Window window, bool waitLonger = false)
    {
        for (var round = 0; round < (waitLonger ? 30 : 8); round++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(waitLonger ? 30 : 15);
        }

        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void Save(Window window, string name)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (ShotFolder is null)
        {
            return;
        }

        Directory.CreateDirectory(ShotFolder);
        frame.Save(Path.Combine(ShotFolder, $"{name}.png"));
    }
}
