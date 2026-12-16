using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using MatCloud.Contract;
using MatDesktop;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;
using ThixBar.Core.Platform;

namespace ThixBar;

/// <summary>
/// "ThixBar --snapshot &lt;folder&gt;": draws the windows of ThixBar into PNG files without a screen (Avalonia headless
/// with Skia, the real windows, themes and fonts of the machine), in light and dark, at 1x and their natural size – the
/// pictures of the design system and of docs/images, in MatDesktop's look. It works in a temporary data folder (Program sets it) with the sample
/// data sources and widgets and their readings (SampleData), a pinned clock, version 1.0.0 on the release channel and a fixed computer name: no
/// source, script, tray icon, registry value, network or update check is touched.
/// </summary>
internal static class Snapshot
{
    public const string Argument = "--snapshot";

    /// <summary>"--language en" draws the pictures in English (German without it).</summary>
    public const string LanguageArgument = "--language";

    /// <summary>What every picture shows as version, channel and computer.</summary>
    public const string Version = "1.0.0";

    public const string Channel = "release";

    public const string MachineName = "ANNA-PC";

    /// <summary>"Now" in every picture (local time): Monday, 30 November 2026, 14:32.</summary>
    public static readonly DateTimeOffset Moment = new(new DateTime(2026, 11, 30, 14, 32, 0, DateTimeKind.Local));

    private const string ProgramFolder = @"C:\Users\Anna\AppData\Local\Programs\ThixBar";
    private const string DataFolder = @"C:\Users\Anna\AppData\Local\ThixBar";
    private const string CloudAddress = "https://cloud.example.com";

    private static readonly string[] Themes = ["light", "dark"];

    private static readonly string[] ThemedPictures =
    [
        "setup-welcome", "setup-options", "setup-progress", "setup-finish", "setup-update", "setup-uninstall",
        "main-widgets", "main-widget", "main-widget-values", "main-widget-entity", "main-entity-picker", "main-widget-look", "main-widget-script", "main-templates", "main-connections", "main-connection", "main-connection-fritz", "main-bar",
        "main-settings", "main-cloud", "main-cloud-code", "main-about", "main-folded", "bar-preview", "widget-window", "widget-fritz", "widget-room", "widget-energy", "widget-energy-hours", "widget-menu", "toast",
    ];

    /// <summary>Every file a snapshot writes (the tray icons are the same in both themes).</summary>
    public static IReadOnlyList<string> FileNames { get; } =
    [
        .. ThemedPictures.SelectMany(name => Themes.Select(theme => $"{name}-{theme}.png")),
        "tray-icon-windows.png", "tray-icon-macos.png",
    ];

    /// <summary>The command: sets Avalonia up headless, draws every picture into the folder, ends with 0 (all written) or 1.</summary>
    public static int Run(string[] args)
    {
        var index = Array.IndexOf(args, Argument);
        if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Usage: ThixBar {Argument} <folder>");
            return 2;
        }

        var folder = Path.GetFullPath(args[index + 1]);
        // the pictures are German (docs/images) unless "--language en" asks for the English ones, whatever the language of the machine
        var language = Array.IndexOf(args, LanguageArgument) is var at and >= 0 && at + 1 < args.Length ? MatDesktop.MatLanguage.Normalize(args[at + 1]) ?? MatDesktop.MatLanguage.German : MatDesktop.MatLanguage.German;
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();
        AvaloniaSynchronizationContext.InstallIfNeeded();
        App.ApplyLanguage(language);

        int exitCode;
        try
        {
            var report = Render(folder);
            foreach (var file in report.Written)
            {
                Console.WriteLine($"written  {Path.Combine(folder, file)}");
            }

            foreach (var (file, reason) in report.Skipped)
            {
                Console.WriteLine($"skipped  {file}: {reason}");
            }

            exitCode = report.Written.Count + report.Skipped.Count == FileNames.Count ? 0 : 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Snapshot failed: {exception}");
            exitCode = 1;
        }

        // The temporary data folder goes again.
        BarStore.Close();
        try
        {
            Directory.Delete(AppPaths.DataDirectory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        return exitCode;
    }

    /// <summary>
    /// Draws every picture into <paramref name="folder"/> (Avalonia must run headless, the data folder must be a fresh
    /// one: the command and the UI tests take care of both). Existing files of the same names are replaced.
    /// </summary>
    public static SnapshotReport Render(string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new SnapshotReport();
        var previousTheme = Application.Current!.RequestedThemeVariant;
        using (Isolate())
        {
            // the setting Language is the one the pictures are drawn in (the row shows it chosen, without "Restart now")
            SettingsService.Update(settings => settings with { Language = MatDesktop.MatLanguage.Setting });
            SampleData.Create();
            foreach (var theme in Themes)
            {
                Application.Current.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
                RenderSetup(folder, theme, report);
                RenderMainWindow(folder, theme, report);
                RenderEntityPicker(folder, theme, report);
                RenderBar(folder, theme, report);
                RenderToast(folder, theme, report);
            }

            RenderTrayIcons(folder, report);
        }

        Application.Current.RequestedThemeVariant = previousTheme;
        return report;
    }

    private static void RenderSetup(string folder, string theme, SnapshotReport report)
    {
        foreach (var page in Enum.GetValues<SetupSnapshotPage>())
        {
            var name = $"setup-{page.ToString().ToLowerInvariant()}";
            if (!OperatingSystem.IsWindows())
            {
                report.Skipped.Add(($"{name}-{theme}.png", "the setup assistant exists on Windows only (macOS: the app bundle and the dmg)"));
                continue;
            }

            RenderSetupPage(folder, $"{name}-{theme}.png", page, report);
        }
    }

    /// <summary>
    /// One page of the setup with fixed values (MatSetupWindow, ThixBarSetup.Create): nothing is installed, removed or asked
    /// from the system. Progress shows the steps of an installation two thirds along (the running bar would show wherever its
    /// animation happens to be), Finish the end of one that worked.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RenderSetupPage(string folder, string file, SetupSnapshotPage page, SnapshotReport report)
    {
        // An update brings 1.0.0 over 0.9.0; the uninstall removes the installed 1.0.0.
        var installed = page == SetupSnapshotPage.Update ? "0.9.0" : Version;
        var hold = new TaskCompletionSource();
        var window = Setup.ThixBarSetup.Create(page == SetupSnapshotPage.Uninstall, page == SetupSnapshotPage.Update, installed, ProgramFolder, async run =>
        {
            if (page != SetupSnapshotPage.Progress)
            {
                return;
            }

            run.Progress.Report(new MatSetupReport(F("Installiere ThixBar nach {0}", "Installing ThixBar to {0}", ProgramFolder), MatSetupStepState.Done));
            run.Progress.Report(new MatSetupReport(T("Programmdatei kopiert", "Program file copied"), MatSetupStepState.Done));
            run.Progress.Report(new MatSetupReport(T("Startmenü-Eintrag angelegt", "Start menu entry created"), MatSetupStepState.Done));
            run.Progress.Report(new MatSetupReport(T("Autostart bei der Windows-Anmeldung eingerichtet", "Autostart at Windows sign-in set up"), MatSetupStepState.Running, 65));
            await hold.Task;
        });
        window.Show();
        Settle(window);
        if (page == SetupSnapshotPage.Options)
        {
            window.GoTo(MatSetupStepKind.Options);
        }
        else if (page is SetupSnapshotPage.Progress or SetupSnapshotPage.Finish)
        {
            _ = window.RunAsync();
        }

        Settle(window);
        Save(window, folder, file, report);
        hold.TrySetResult();
        Settle(window);
        window.Close();
    }

    private static void RenderMainWindow(string folder, string theme, SnapshotReport report)
    {
        var settings = SettingsService.Get();
        var window = new MainWindow();
        window.ShowFromTray();
        window.Width = settings.WindowWidth;
        window.Height = settings.WindowHeight;
        Settle(window, waitLonger: true);

        var widgets = WidgetService.List();
        var wan = widgets.First(widget => widget.TemplateId == "unifi-wan");
        var script = widgets.First(widget => widget.PrimarySource == WidgetSource.Script);
        var cpu = widgets.First(widget => widget.TemplateId == "cpu-load");
        var thermostat = widgets.First(widget => widget.TemplateId == "ha-thermostat");
        foreach (var (name, show) in new (string, Action)[]
                 {
                     ("widgets", () =>
                     {
                         window.ShowWidgets();
                         window.WidgetsPage.Table.SelectedItem = window.WidgetsPage.Widgets.First(widget => widget.Id == wan.Id);
                     }),
                     ("widget", () => window.ShowWidget(wan.Id)),
                     ("widget-values", () =>
                     {
                         window.ShowWidget(wan.Id);
                         window.WidgetsPage.Form.Tabs.SelectedIndex = 1;
                     }),
                     ("widget-entity", () =>
                     {
                         window.ShowWidget(thermostat.Id);
                         window.WidgetsPage.Form.Tabs.SelectedIndex = 1;
                     }),
                     ("widget-look", () =>
                     {
                         window.ShowWidget(cpu.Id);
                         window.WidgetsPage.Form.Tabs.SelectedIndex = 2;
                     }),
                     ("widget-script", () =>
                     {
                         window.ShowWidget(script.Id);
                         window.WidgetsPage.Form.Tabs.SelectedIndex = 1;
                     }),
                     ("templates", window.ShowTemplates),
                     ("connections", window.ShowConnections),
                     ("connection", () =>
                     {
                         window.ShowConnections();
                         window.ConnectionsPage.ShowEdit(ConnectionService.List().First(connection => connection.Kind == ConnectionKind.UniFi));
                         window.ConnectionsPage.Form.Tabs.SelectedIndex = 1;
                     }),
                     ("connection-fritz", () =>
                     {
                         // the FRITZ!Box with its user, and what "Verbindung testen" says of a 7590 AX (no box is asked)
                         window.ShowConnections();
                         window.ConnectionsPage.ShowEdit(ConnectionService.List().First(connection => connection.Kind == ConnectionKind.FritzBox));
                         window.ConnectionsPage.Form.Tabs.SelectedIndex = 1;
                         window.ConnectionsPage.Form.Message.Show(
                             T("Verbunden mit FRITZ!Box 7590 AX · FRITZ!OS 8.02 · Anmeldung als „thixbar“ OK · Geschwindigkeit ohne Anmeldung (UPnP-Status an) · darf das Gästenetz schalten",
                                 "Connected to FRITZ!Box 7590 AX · FRITZ!OS 8.02 · signed in as “thixbar” OK · speed without sign-in (UPnP status on) · may switch the guest network"),
                             Controls.InfoSeverity.Success);
                     }),
                     ("bar", window.ShowBar),
                 })
        {
            show();
            Settle(window, waitLonger: true);
            SampleData.UseReadings();
            Settle(window, waitLonger: true);
            if (name == "widget-entity")
            {
                // the fields of Home Assistant: the kind, the entity as a row, the attribute
                ScrollTo(window.WidgetsPage.Form.ValueEditors[0].ModeBox);
                Settle(window, waitLonger: true);
            }

            Save(window, folder, $"main-{name}-{theme}.png", report);
        }

        window.WidgetsPage.ShowList();
        window.ConnectionsPage.ShowList();

        window.ShowSettings(Pages.SettingsPage.GeneralTab);
        Settle(window);
        Save(window, folder, $"main-settings-{theme}.png", report);

        // The cloud tab: the sign-in in the browser first, then the code it shows while the person confirms it there (no network: the code is
        // a fixed one).
        window.ShowSettings(Pages.SettingsPage.CloudTab);
        var settingsPage = window.SettingsPage;
        settingsPage.ServerUrlBox.Text = CloudAddress;
        Settle(window);
        Save(window, folder, $"main-cloud-{theme}.png", report);
        settingsPage.ShowBrowserCode(new DeviceLinkStart("KXQ4-7MPA", $"{CloudAddress}/Connect?code=KXQ4-7MPA", "", 600, 2));
        Settle(window);
        Save(window, folder, $"main-cloud-code-{theme}.png", report);
        settingsPage.ShowSignInWay(password: false);
        Settle(window);

        // The about page tells this machine's system and folder: the pictures show a typical installation instead.
        window.ShowAbout();
        var about = (Pages.AboutPage)window.CurrentPage!;
        about.SystemText.Text = OperatingSystem.IsMacOS()
            ? $"macOS 15.5 ({UpdateService.PlatformKey}), .NET 10.0.0"
            : $"Microsoft Windows 10.0.26100 ({UpdateService.PlatformKey}), .NET 10.0.0";
        about.DataText.Text = OperatingSystem.IsMacOS() ? "/Users/anna/Library/Application Support/ThixBar" : DataFolder;
        Settle(window);
        Save(window, folder, $"main-about-{theme}.png", report);

        window.ShowWidgets();
        window.ToggleSidebar();
        Settle(window, waitLonger: true);
        Save(window, folder, $"main-folded-{theme}.png", report);
        window.ToggleSidebar();
        Settle(window);

        window.IsExiting = true;
        window.Close();
    }

    /// <summary>Scrolls the page so that the control is near the top of what shows.</summary>
    private static void ScrollTo(Control control)
    {
        var viewer = Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ScrollViewer>(control);
        if (viewer?.Content is Visual content && control.TranslatePoint(new Point(0, 0), content) is { } point)
        {
            viewer.Offset = new Vector(viewer.Offset.X, Math.Max(0, point.Y - 40));
        }
    }

    /// <summary>The picker of the entities of Home Assistant over the value form: the rooms of the sample home, the kinds with their counts.</summary>
    private static void RenderEntityPicker(string folder, string theme, SnapshotReport report)
    {
        var home = ConnectionService.OfKind(ConnectionKind.HomeAssistant).First(connection => connection.Name == SampleData.HomeAssistantName);
        var picker = new Dialogs.EntityPickerDialog(home.Id, SampleData.Catalog(), Dialogs.EntityPickerMode.One, ["light.bad_spiegel"]);
        picker.Show();
        Settle(picker, waitLonger: true);
        Save(picker, folder, $"main-entity-picker-{theme}.png", report);
        picker.Close();
        Settle(picker);
    }

    /// <summary>
    /// The bar itself: the widgets on a Windows task bar and in a macOS menu bar (the preview the page "Darstellung" shows), the windows of the
    /// UniFi widget and of the speed of the FRITZ!Box as a click opens them, and the menu of a widget (right click).
    /// </summary>
    private static void RenderBar(string folder, string theme, SnapshotReport report)
    {
        SampleData.UseReadings();
        var preview = new Bar.BarPreview(live: true) { Margin = new Thickness(18) };
        var host = new Window { Width = 1220, SizeToContent = SizeToContent.Height, Content = preview };
        host.Use(Window.BackgroundProperty, "Mat.Surface");
        host.Show();
        preview.ShowLive();
        Settle(host, waitLonger: true);
        Save(host, folder, $"bar-preview-{theme}.png", report);
        host.Close();

        var wan = WidgetService.List().First(widget => widget.TemplateId == "unifi-wan");
        var popup = new Bar.WidgetWindow(wan.Id);
        popup.Show();
        Settle(popup, waitLonger: true);
        Save(popup, folder, $"widget-window-{theme}.png", report);
        popup.CloseOnce();

        var fritzBox = WidgetService.List().First(widget => widget.TemplateId == "fritz-speed");
        var fritzWindow = new Bar.WidgetWindow(fritzBox.Id);
        fritzWindow.Show();
        Settle(fritzWindow, waitLonger: true);
        Save(fritzWindow, folder, $"widget-fritz-{theme}.png", report);
        fritzWindow.CloseOnce();

        var room = WidgetService.List().First(widget => widget.TemplateId == "ha-room");
        var roomWindow = new Bar.WidgetWindow(room.Id);
        roomWindow.Show();
        Settle(roomWindow, waitLonger: true);
        Save(roomWindow, folder, $"widget-room-{theme}.png", report);
        roomWindow.CloseOnce();

        var energy = WidgetService.List().First(widget => widget.TemplateId == "ha-energy-flow");
        var energyWindow = new Bar.WidgetWindow(energy.Id);
        energyWindow.Show();
        Settle(energyWindow, waitLonger: true);
        Save(energyWindow, folder, $"widget-energy-{theme}.png", report);
        energyWindow.EnergyDay?.Choose(Bar.EnergyChartView.Hours);
        Settle(energyWindow, waitLonger: true);
        Save(energyWindow, folder, $"widget-energy-hours-{theme}.png", report);
        energyWindow.CloseOnce();

        var menu = new Bar.WidgetMenuWindow(wan.Id, () => { });
        menu.Show();
        Settle(menu, waitLonger: true);
        Save(menu, folder, $"widget-menu-{theme}.png", report);
        menu.CloseOnce();
        Settle(menu);
    }

    private static void RenderToast(string folder, string theme, SnapshotReport report)
    {
        var toast = MatNotification.Show(T("Home Assistant Energie", "Home Assistant energy"), T("3,6 kW – über der kritischen Schwelle.", "3.6 kW – above the critical threshold."), isWarning: true);
        Settle(toast);
        Save(toast, folder, $"toast-{theme}.png", report);
        toast.Close();
        Settle(toast);
    }

    /// <summary>The tray / menu bar icons at 64 px, as MatDesktop draws them (TRAY-02): the mark with the green dot – and on macOS the template image.</summary>
    private static void RenderTrayIcons(string folder, SnapshotReport report)
    {
        foreach (var (template, platform) in new[] { (false, "windows"), (true, "macos") })
        {
            var name = $"tray-icon-{platform}.png";
            using var mark = Tray.TrayIcon.Mark(template);
            File.WriteAllBytes(Path.Combine(folder, name), MatTrayIcons.Png(mark, MatState.Running, template));
            report.Written.Add(name);
        }
    }

    /// <summary>Waits for a task of the UI thread while the dispatcher keeps running (its continuations come back to this thread).</summary>
    private static void Wait(Task task)
    {
        while (!task.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }

        task.GetAwaiter().GetResult();
    }

    /// <summary>Lets the dispatcher, the layout and the render timer run; longer for the background image decoding and animations.</summary>
    private static void Settle(TopLevel topLevel, bool waitLonger = false)
    {
        for (var round = 0; round < (waitLonger ? 40 : 8); round++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(waitLonger ? 40 : 15);
        }

        Dispatcher.UIThread.RunJobs();
        topLevel.UpdateLayout();
    }

    private static void Save(TopLevel topLevel, string folder, string name, SnapshotReport report)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        // "using" keeps the bitmap alive until Skia has encoded it (otherwise the finalizer may free its pixels mid-encode) and frees it right after
        using var frame = topLevel.CaptureRenderedFrame() ?? throw new InvalidOperationException($"{name}: no frame was rendered");
        frame.Save(Path.Combine(folder, name));
        report.Written.Add(name);
    }

    /// <summary>Pins clock (and the dots of the energy flow), version and computer name and keeps tokens, policies and autostart in memory.</summary>
    private static IDisposable Isolate()
    {
        AppClock.Pin(Moment);
        AppInfo.Pin(Version, Channel, buildNumber: 0, MachineName);
        AutostartService.UseInMemoryEntry(true);
        TokenStore.UseMemoryForTests(true);
        AccessPolicy.UsePolicyReaderForTests(_ => false);
        ProcessRunner.ForTests = (_, _) => new ProcessResult(0, "", "");
        SystemStats.ForTests = new SystemStatsFake();
        Bar.FlowClock.PinnedSeconds = 0.35; // the dots of the energy flow stand still
        return new Restore(() =>
        {
            Bar.FlowClock.PinnedSeconds = null;
            SystemStats.ForTests = null;
            ProcessRunner.ForTests = null;
            AccessPolicy.UsePolicyReaderForTests(null);
            TokenStore.UseMemoryForTests(false);
            AutostartService.UseInMemoryEntry(null);
            AppInfo.Pin(null);
            AppClock.Pin(null);
        });
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}

/// <summary>What a snapshot wrote (file names) and what it left out, with the reason.</summary>
internal sealed class SnapshotReport
{
    public List<string> Written { get; } = [];

    public List<(string File, string Reason)> Skipped { get; } = [];
}

/// <summary>The pages of the setup that "ThixBar --snapshot" draws (setup-welcome ... setup-uninstall).</summary>
internal enum SetupSnapshotPage
{
    Welcome,
    Options,
    Progress,
    Finish,
    Update,
    Uninstall,
}
