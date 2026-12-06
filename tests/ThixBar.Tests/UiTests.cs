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
    public void Anwendung_ins_Tray_minimieren_turned_off_takes_the_tray_icon_away_and_closing_ends_ThixBar()
    {
        using var data = new TestData();
        var icon = new Avalonia.Controls.TrayIcon();
        Avalonia.Controls.TrayIcon.SetIcons(Application.Current!, [icon]);
        var window = Open();
        var exits = 0;
        window.ExitRequested += (_, _) => exits++;
        try
        {
            // on by default (ThixBar lives in the task bar): the icon is there, the X only hides
            Assert.True(SettingsService.Get().MinimizeToTray);
            TrayBehavior.ApplyTrayIcon();
            Assert.True(icon.IsVisible);
            window.CloseToTrayOrExit();
            Settle(window);
            Assert.False(window.IsVisible);
            Assert.Equal(0, exits);

            // turned off in Einstellungen › Allgemein: no icon, the X ends ThixBar instead of hiding into a tray that is not there
            window.ShowFromTray();
            window.ShowSettings();
            Settle(window);
            var page = window.SettingsPage;
            Assert.True(page.TraySwitch.IsChecked);
            Assert.Contains("Schließen beendet ThixBar", page.TrayRow.Description);
            page.TraySwitch.IsChecked = false;
            Settle(window);
            Assert.False(SettingsService.Get().MinimizeToTray);
            TrayBehavior.ApplyTrayIcon();
            Assert.False(icon.IsVisible);
            window.Close();
            Settle(window);
            Assert.Equal(1, exits);
            Assert.True(window.IsVisible);

            // on again: the icon comes back, the X hides
            page.TraySwitch.IsChecked = true;
            Settle(window);
            TrayBehavior.ApplyTrayIcon();
            Assert.True(icon.IsVisible);
            window.Close();
            Settle(window);
            Assert.False(window.IsVisible);
            Assert.Equal(1, exits);
        }
        finally
        {
            Avalonia.Controls.TrayIcon.SetIcons(Application.Current!, []);
            icon.Dispose();
        }
    }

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
        Assert.Equal("CPU", form.NameBox.Text);
        // buttons with icon and words carry the words as their name (screen readers, UI Automation)
        Assert.Equal("Speichern", Avalonia.Automation.AutomationProperties.GetName(form.SaveButton));
        Assert.Equal("Jetzt testen", Avalonia.Automation.AutomationProperties.GetName(form.TestButton));
        WaitUntil(window, () => form.PreviewState.StartsWith("Gelesen um", StringComparison.Ordinal));
        Assert.Equal("23 %", form.Preview.WindowsStrip.Chips.Single().Text);
        Assert.NotNull(form.Preview.WindowsStrip.Chips.Single().Sparkline);
        Save(window, "widget-new");

        // the look changes the preview at once, without asking the source again
        var programs = data.Programs.Count;
        form.LabelBox.Text = "Prozessor";
        WaitUntil(window, () => form.Preview.WindowsStrip.Chips.Single().Text == "Prozessor 23 %");
        Assert.Equal(programs, data.Programs.Count);

        form.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window, waitLonger: true);
        Assert.NotSame(form, page.Content);
        Assert.Equal("Das Widget „CPU“ ist gespeichert.", page.Message.Text);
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
    public void The_widget_form_shows_only_the_fields_of_each_value_and_errors_at_their_field_in_their_value()
    {
        using var data = new TestData();
        var window = Open();
        window.ShowNewWidget(Inputs.Widget("Neu"));
        Settle(window, waitLonger: true);
        var form = window.WidgetsPage.Form;
        form.Tabs.SelectedIndex = 1;
        form.SourceBox.SelectedIndex = (int)WidgetSource.HomeAssistant;
        Settle(window);
        Assert.True(IsShown(form, "Value0.Entities"));
        Assert.False(IsShown(form, "Value0.Script"));
        Assert.False(IsShown(form, "Value0.Domain"));
        form.ValueEditors[0].ModeBox.SelectedIndex = (int)HomeAssistantMode.Area;
        Settle(window);
        Assert.True(IsShown(form, "Value0.Area"));
        Assert.False(IsShown(form, "Value0.Entities"));

        form.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window, waitLonger: true);
        Assert.Equal(1, form.Tabs.SelectedIndex);
        Assert.Equal("Bitte eine Home-Assistant-Datenquelle wählen (oder unter „Datenquellen“ anlegen).", FieldError(form, "Value0.Connection"));

        form.SourceBox.SelectedIndex = (int)WidgetSource.Script;
        Settle(window);
        Assert.True(IsShown(form, "Value0.Script"));
        Assert.False(IsShown(form, "Value0.Entities"));
        form.SourceBox.SelectedIndex = (int)WidgetSource.System;
        form.MetricBox.SelectedIndex = (int)SystemMetric.Disk;
        Settle(window);
        Assert.True(IsShown(form, "Value0.Target"));
        Assert.Contains(form.ValueEditors[0].DriveBox.Items.Cast<object>(), item => item.ToString() == "Alle Laufwerke (jedes ein Wert)");
        form.MetricBox.SelectedIndex = (int)SystemMetric.CpuLoad;
        Settle(window);
        Assert.False(IsShown(form, "Value0.Target"));

        // a second value: its own card, its own fields; an error in it unfolds it and names it
        form.AddValueButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.Equal(2, form.ValueEditors.Count);
        var second = form.ValueEditors[1];
        second.SourceBox.SelectedIndex = (int)WidgetSource.Ping;
        Settle(window);
        Assert.True(IsShown(form, "Value1.PingHost"));
        second.IsExpanded = false;
        var input = form.Read();
        Assert.Equal([WidgetSource.System, WidgetSource.Ping], input.Values.Select(value => value.Source));
        second.SourceBox.SelectedIndex = (int)WidgetSource.Web;
        Settle(window);
        form.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window, waitLonger: true);
        Assert.True(second.IsExpanded);
        Assert.Equal("Das ist keine Web-Adresse (https://…).", FieldError(form, "Value1.WebUrl"));

        // up and down, and away: the numbers and the names of the fields follow
        second.UpButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.Equal((second, 0), (form.ValueEditors[0], second.Index));
        Assert.True(IsShown(form, "Value0.WebUrl"));
        second.RemoveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.Single(form.ValueEditors);
        Assert.False(form.ValueEditors[0].RemoveButton.IsEnabled);
        Save(window, "widget-form");
        window.Close();
    }

    [AvaloniaFact]
    public void Every_template_saves_through_the_form_as_it_comes()
    {
        using var data = new TestData();
        data.AddHomeAssistant();
        data.AddUniFi();
        data.AddFritzBox();
        var window = Open();
        foreach (var template in TemplateService.All)
        {
            window.ShowNewWidget(TemplateService.InputFor(template));
            Settle(window);
            var form = window.WidgetsPage.Form;
            Assert.True(form.Save() is not null, $"{template.Id}: {form.Message.Text} {string.Join(" ", Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(form).OfType<MatFormField>().Where(field => field.Error is not null).Select(field => field.Error))}");
            Assert.Equal(template.Widget.QuickActions.Count, WidgetService.List().Single(widget => widget.TemplateId == template.Id).QuickActions.Count);
        }

        window.Close();
    }

    [AvaloniaFact]
    public void The_look_of_a_widget_is_its_control_with_colours_of_the_theme_or_its_own()
    {
        using var data = new TestData();
        var window = Open();
        window.ShowNewWidget(Inputs.Widget("System", Inputs.Computer(SystemMetric.CpuLoad, label: "CPU"), Inputs.Computer(SystemMetric.Memory, label: "RAM")));
        Settle(window, waitLonger: true);
        var form = window.WidgetsPage.Form;
        WaitUntil(window, () => form.PreviewState.StartsWith("Gelesen um", StringComparison.Ordinal));
        form.Tabs.SelectedIndex = 2;
        form.VisualBox.SelectedItem = WidgetVisual.Bars;
        Settle(window, waitLonger: true);
        Assert.True(IsShown(form, "Chart"));
        Assert.False(IsShown(form, "GraphStyle"));
        WaitUntil(window, () => form.Preview.WindowsStrip.Chips.Single().Bars is { Count: 2 });
        Assert.Equal([0.23, 0.69], form.Preview.WindowsStrip.Chips.Single().Bars!.Fractions.Select(fraction => Math.Round(fraction, 2)));

        form.VisualBox.SelectedItem = WidgetVisual.Gauge;
        Settle(window, waitLonger: true);
        Assert.False(IsShown(form, "GraphStyle"));
        WaitUntil(window, () => form.Preview.WindowsStrip.Chips.Single().Gauges.Count == 2);

        form.VisualBox.SelectedItem = WidgetVisual.Graph;
        Settle(window, waitLonger: true);
        Assert.True(IsShown(form, "GraphStyle"));
        form.GraphStyleBox.SelectedIndex = (int)GraphStyle.Columns;
        form.BackgroundBox.Color = WidgetColor.FromRgb(30, 30, 60);
        form.TextColorBox.Color = WidgetColor.Green;
        form.ValueEditors[1].ColorBox.Color = WidgetColor.FromRgb(255, 136, 0);
        form.ValueEditors[1].MinWidthBox.Value = 5;
        Settle(window, waitLonger: true);
        Save(window, "widget-look");
        var widget = Assert.IsType<Widget>(form.Save());
        Assert.Equal((WidgetVisual.Graph, GraphStyle.Columns, "#1E1E3C", "Green"), (widget.Look.Visual, widget.Look.GraphStyle, widget.Look.Background.Key, widget.Look.TextColor.Key));
        Assert.Equal(("#FF8800", 5), (widget.Values[1].Look.Color.Key, widget.Values[1].Look.MinWidth));

        // "Eigene Farbe": the colour picker has its look (spectrum, sliders, hex)
        form.BackgroundBox.Flyout!.ShowAt(form.BackgroundBox);
        Settle(window, waitLonger: true);
        var picker = form.BackgroundBox.Picker();
        Assert.Equal(Avalonia.Media.Color.FromRgb(30, 30, 60), picker.Color);
        Assert.NotEmpty(Avalonia.VisualTree.VisualExtensions.GetVisualChildren(picker));
        form.BackgroundBox.Flyout.Hide();

        // the icons of the values stay what the template says (also those the choice does not list first)
        window.ShowNewWidget(TemplateService.InputFor(TemplateService.Find("network")!));
        Settle(window, waitLonger: true);
        var network = Assert.IsType<Widget>(window.WidgetsPage.Form.Save());
        Assert.Equal(["arrow-up", "arrow-down"], network.Values.Select(value => value.Look.Icon));
        window.Close();
    }

    [AvaloniaFact]
    public void A_script_is_tested_as_it_is_written_and_a_script_from_another_device_is_allowed_in_the_form()
    {
        using var data = new TestData();
        data.ProgramAnswer = (_, _) => new ProcessResult(0, "Build OK", "");
        var window = Open();
        window.ShowNewWidget(Inputs.Widget("Build", Inputs.Script("")));
        Settle(window, waitLonger: true);
        var form = window.WidgetsPage.Form;
        form.ScriptBox.Text = "Get-Build";
        Wait(window, form.TestAsync());
        Assert.EndsWith("· Build OK", form.PreviewState, StringComparison.Ordinal);
        Assert.Equal("Build OK", form.Preview.MacStrip.Chips.Single().Text);

        // from another device: not trusted here – the form offers to allow it
        var foreign = new Widget { Name = "Fremd", Values = [Inputs.Script("Get-Secret")], CreateDate = AppClock.UtcNow, UpdateDate = AppClock.UtcNow };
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
    public void A_fritzbox_is_made_and_tested_on_its_page_with_its_user_and_the_words_where_the_box_keeps_its_users()
    {
        using var data = new TestData();
        var window = Open();
        window.ShowNewConnection(ConnectionKind.FritzBox);
        Settle(window, waitLonger: true);
        var form = window.ConnectionsPage.Form;
        Assert.Equal("http://fritz.box", form.UrlBox.Text);
        Assert.False(IsShown(form, "Site"));
        form.Tabs.SelectedIndex = 1;
        Settle(window);
        Assert.True(form.FritzBoxHint.IsEffectivelyVisible);
        Assert.Contains("FRITZ!Box › System › FRITZ!Box-Benutzer", form.FritzBoxHint.Text, StringComparison.Ordinal);
        Assert.Contains("„FRITZ!Box Einstellungen“", form.FritzBoxHint.Text, StringComparison.Ordinal);
        Assert.True(IsShown(form, "UserName"));
        Assert.True(IsShown(form, "Secret"));
        Assert.False(IsShown(form, "UniFiAuth"));
        Save(window, "connection-fritz");

        form.NameBox.Text = "FRITZ!Box";
        form.UrlBox.Text = "http://fritz.test";
        form.UserNameBox.Text = FakeServer.FritzBoxUser;
        Wait(window, form.TestAsync());
        Assert.Equal("Bitte das Kennwort des FRITZ!Box-Benutzers angeben.", FieldError(form, "Secret"));
        form.SecretBox.Text = FakeServer.FritzBoxPassword;
        Wait(window, form.TestAsync());
        Assert.Equal("Verbunden mit FRITZ!Box 7590 AX · FRITZ!OS 8.02 · Anmeldung als „thixbar“ OK · Geschwindigkeit ohne Anmeldung (UPnP-Status an) · darf das Gästenetz schalten",
            form.Message.Text);
        form.SecretBox.Text = "falsch";
        Wait(window, form.TestAsync());
        Assert.Equal("Benutzer oder Kennwort der FRITZ!Box stimmen nicht (FRITZ!Box › System › FRITZ!Box-Benutzer).", form.Message.Text);
        form.SecretBox.Text = FakeServer.FritzBoxPassword;
        form.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window, waitLonger: true);
        var connection = Assert.IsType<Connection>(Assert.Single(window.ConnectionsPage.Table.Items));
        Assert.Equal((ConnectionKind.FritzBox, FakeServer.FritzBoxUser, true), (connection.Kind, connection.UserName, connection.HasSecret));
        window.Close();
    }

    [AvaloniaFact]
    public void A_fritzbox_value_has_its_fields_and_its_guest_network_switches_in_the_bar_and_in_the_window()
    {
        using var data = new TestData();
        var box = data.AddFritzBox();
        var window = Open();
        window.ShowNewWidget(TemplateService.InputFor(TemplateService.Find("fritz-guest")!));
        Settle(window, waitLonger: true);
        var form = window.WidgetsPage.Form;
        form.Tabs.SelectedIndex = 1;
        Settle(window);
        var editor = form.ValueEditors[0];
        Assert.True(IsShown(form, "Value0.FritzBoxMetric"));
        Assert.False(IsShown(form, "Value0.UniFiMetric"));
        Assert.NotNull(editor.FritzBoxConnectionBox.SelectedItem);
        Assert.Contains("„FRITZ!Box Einstellungen“", editor.FritzBoxHint, StringComparison.Ordinal);
        editor.FritzBoxMetricBox.SelectedIndex = (int)FritzBoxMetric.Throughput;
        Settle(window);
        Assert.Contains("Statusinformationen über UPnP übertragen", editor.FritzBoxHint, StringComparison.Ordinal);
        editor.FritzBoxMetricBox.SelectedIndex = (int)FritzBoxMetric.GuestWifi;
        Settle(window);
        Save(window, "widget-fritz-values");

        // the actions: a click and two quick actions with what they do to the guest network
        form.Tabs.SelectedIndex = 3;
        Settle(window);
        Assert.Equal([1, 2], form.QuickActionEditors.Select(action => action.GuestBox.SelectedIndex));
        Assert.All(form.QuickActionEditors, action => Assert.True(action.GuestBox.IsEffectivelyVisible));

        // tested: the switch of the preview is on
        Wait(window, form.TestAsync());
        Assert.True(form.Preview.WindowsStrip.Chips.Single().Switch!.IsOn);
        var widget = Assert.IsType<Widget>(form.Save());
        Assert.Equal((ActionKind.FritzBoxGuestNetwork, "toggle", box.Id), (widget.Click.Kind, widget.Click.Target, widget.Values[0].FritzBox.ConnectionId));
        Assert.Equal(["on", "off"], widget.QuickActions.Select(action => action.Target));
        window.Close();

        // the bar: the switch; a click switches the guest network off (what the click of the bar runs)
        var reading = WidgetEngine.ReadOnceAsync(widget).GetAwaiter().GetResult();
        WidgetEngine.UseReadings([widget], [reading], new Dictionary<Guid, IReadOnlyList<HistoryPoint>>());
        var strip = new Bar.BarStrip { Dark = false };
        var host = new Window { Content = strip, Width = 400, Height = 60 };
        host.Show();
        Settle(host, waitLonger: true);
        Assert.Equal("Gäste an", strip.Chips.Single().Text);
        Assert.True(strip.Chips.Single().Switch!.IsOn);
        Wait(host, ActionService.RunAsync(widget, widget.Click));
        Assert.False(data.Server.FritzGuestOn);
        host.Close();

        // the window: the guest network as a row with its switch – on again from there
        reading = WidgetEngine.ReadOnceAsync(widget).GetAwaiter().GetResult();
        WidgetEngine.UseReadings([widget], [reading], new Dictionary<Guid, IReadOnlyList<HistoryPoint>>());
        var popup = new Bar.WidgetWindow(widget.Id);
        popup.Show();
        Settle(popup, waitLonger: true);
        var row = Assert.Single(popup.EntityRows);
        Assert.Equal("Gästenetz „FRITZ!Box Gastzugang“", row.Entity.Name);
        Assert.False(row.Toggle!.IsChecked);
        Save(popup, "widget-fritz-guest");
        row.Toggle.IsChecked = true;
        WaitUntil(popup, () => data.Server.FritzGuestOn);
        Assert.True(data.Server.FritzGuestOn);

        // the box refuses (the right is missing): the window says why in words
        data.Server.FritzMaySwitch = false;
        Thread.Sleep(350);
        row.Toggle.IsChecked = false;
        WaitUntil(popup, () => popup.Message.Text?.Contains("FRITZ!Box Einstellungen", StringComparison.Ordinal) == true);
        Assert.Contains("„FRITZ!Box Einstellungen“", popup.Message.Text, StringComparison.Ordinal);
        Assert.True(data.Server.FritzGuestOn);
        popup.CloseOnce();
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
        Assert.Equal("23,8 Mbit/s 124,6 Mbit/s", popup.ValueText);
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
    public void The_energy_widget_draws_the_flow_of_home_assistant_in_the_bar_and_its_window()
    {
        using var data = new TestData();
        data.AddHomeAssistant();
        var energy = WidgetService.Create(TemplateService.InputFor(TemplateService.Find("ha-energy-flow")!));
        var reading = WidgetEngine.ReadOnceAsync(energy).GetAwaiter().GetResult();
        WidgetEngine.UseReadings([energy], [reading], new Dictionary<Guid, IReadOnlyList<HistoryPoint>>());

        // the bar: sun → home → grid, the dots run from the sun into the home and out of it into the grid (the sun gives more than the home needs)
        var strip = new Bar.BarStrip { Dark = true };
        var host = new Window { Content = strip, SizeToContent = SizeToContent.Width, Height = 60 };
        host.Show();
        Settle(host, waitLonger: true);
        var chip = strip.Chips.Single();
        Assert.Equal([1, 1], chip.FlowDots.Select(dots => dots.Direction));
        Assert.Equal(["1,20 kW", "3,40 kW", "-1,80 kW", "76 %"], chip.ValueTexts.Select(text => text.Text).OrderBy(text => text != "1,20 kW").ThenBy(text => text != "3,40 kW").ThenBy(text => text != "-1,80 kW"));
        Save(host, "bar-energy");
        host.Close();

        // the window: like the energy dashboard of Home Assistant – the nodes with their numbers, the flows, the devices, now and today
        var popup = new Bar.WidgetWindow(energy.Id);
        popup.Show();
        Settle(popup, waitLonger: true);
        var flow = popup.Energy!;
        Assert.False(flow.ShowsToday);
        Assert.Contains("Solar 3,40 kW", flow.NodeTexts);
        Assert.Contains("Haus 1,20 kW", flow.NodeTexts);
        Assert.Contains("Netz → 0,00 kW ← 1,80 kW", flow.NodeTexts);
        Assert.Contains("Akku 76 % ↓ 0,40 kW ↑ 0,00 kW", flow.NodeTexts);
        Assert.Equal(3, flow.Lines.Flows.Count(amount => amount > 0));
        Assert.Equal(["Waschmaschine 0,31 kW"], flow.DeviceTexts);
        Save(popup, "widget-energy");
        flow.Choose(today: true);
        Settle(popup);
        Assert.Contains("Haus 1,70 kWh", flow.NodeTexts);
        Assert.Equal(["Waschmaschine 0,90 kWh"], flow.DeviceTexts);

        // under it the course of today: the power curve with the key figures, the curve of the last readings gives way to it
        var day = popup.EnergyDay!;
        Assert.False(popup.Chart.IsEffectivelyVisible);
        Assert.True(day.OffersPower && day.OffersHours);
        Assert.Equal(Bar.EnergyChartView.Power, day.View);
        Assert.Equal(6, day.Chart.Count);
        Assert.Equal(["Solar", "Haus", "Einspeisung", "Akku", "Ladestand"], day.LegendTexts);
        Assert.Equal(["Autarkie 71 %", "Eigenverbrauch 43 %", "Ertrag 3,00 kWh", "Bezug 0,50 kWh", "Einspeisung 1,70 kWh"], day.KpiTexts);

        // the pointer on the curve: a line and every value of that moment
        var start = new DateTimeOffset(Core.Infrastructure.AppClock.Today);
        var ten = start.AddHours(10).AddMinutes(10);
        var pointer = day.Chart.TranslatePoint(new Point(day.Chart.XOf(ten), 60), popup)!.Value;
        popup.MouseMove(pointer);
        Settle(popup);
        Assert.Equal($"{ten.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)} · Solar 3,40 kW · Haus 1,20 kW · Einspeisung 1,80 kW · Akku lädt 0,40 kW · Ladestand 72 %", day.Chart.HoverText);
        Save(popup, "widget-energy-hover");
        day.Chart.HoverAt(day.Chart.XOf(start.AddHours(20)));
        Assert.Equal("", day.Chart.HoverText);

        // the energy of every hour: what the home used from where, where the rest went
        day.HoursButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(popup);
        Assert.Equal(Bar.EnergyChartView.Hours, day.View);
        Assert.True(day.HoursButton.IsChecked == true && day.PowerButton.IsChecked == false);
        Assert.Equal(2, day.Chart.Count);
        Assert.Equal(["Solar", "Akku", "Netz", "Einspeisung", "In den Akku"], day.LegendTexts);
        day.Chart.HoverAt(day.Chart.XOf(start.AddHours(9.5)));
        Assert.StartsWith($"{start.AddHours(9).ToLocalTime().ToString("HH", System.Globalization.CultureInfo.InvariantCulture)}–", day.Chart.HoverText);
        Assert.Contains(" · Verbrauch ", day.Chart.HoverText);
        Save(popup, "widget-energy-hours");

        // a new reading keeps the view the person chose
        WidgetEngine.RefreshAsync(energy.Id).GetAwaiter().GetResult();
        Settle(popup);
        Assert.Equal(Bar.EnergyChartView.Hours, popup.EnergyDay!.View);
        day.PowerButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(Bar.EnergyChartView.Power, day.View);
        popup.CloseOnce();
    }

    [AvaloniaFact]
    public void The_window_of_a_room_switches_dims_and_sets_the_thermostat_in_home_assistant()
    {
        using var data = new TestData();
        var home = data.AddHomeAssistant();
        var room = WidgetService.Create(Inputs.Widget("Wohnzimmer", Inputs.HomeAssistant(home.Id, new() { Mode = HomeAssistantMode.Area, Area = "Wohnzimmer" })));
        var reading = WidgetEngine.ReadOnceAsync(room).GetAwaiter().GetResult();
        WidgetEngine.UseReadings([room], [reading], new Dictionary<Guid, IReadOnlyList<HistoryPoint>>());
        var popup = new Bar.WidgetWindow(room.Id);
        popup.Show();
        Settle(popup, waitLonger: true);
        Assert.Equal(["Wohnzimmer Licht", "Heizung", "Luftfeuchte", "Wohnzimmer Temperatur"], popup.EntityRows.Select(row => row.Entity.Name));
        Save(popup, "widget-room");
        data.Server.Requests.Clear();

        var light = popup.EntityRows[0];
        light.Toggle!.IsChecked = false;
        WaitUntil(popup, () => data.Server.Requests.Any(request => request.Path == "/api/services/light/turn_off"));
        Assert.Contains(data.Server.Requests, request => request.Path == "/api/services/light/turn_off" && request.Body == """{"entity_id":"light.wohnzimmer"}""");
        light.Slider!.Value = 35;
        Wait(popup, light.FlushAsync());
        Assert.Contains(data.Server.Requests, request => request.Body == """{"brightness_pct":35,"entity_id":"light.wohnzimmer"}""");

        var heating = popup.EntityRows[1];
        Assert.Equal("22,0 °C", heating.Target!.Text);
        heating.Buttons.Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == "Wärmer").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        heating.Buttons.Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == "Wärmer").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("23,0 °C", heating.Target.Text);
        Wait(popup, heating.FlushAsync());
        Assert.Single(data.Server.Requests, request => request.Path == "/api/services/climate/set_temperature" && request.Body == """{"temperature":23,"entity_id":"climate.wohnzimmer"}""");
        Assert.Null(popup.EntityRows[2].Toggle);

        // a new reading changes a row in place: the same dimmer, now at the new brightness (focus and pointer stay)
        var dimmer = light.Slider;
        Thread.Sleep(350);
        light.Update(light.Entity with { State = "on", Brightness = 20 });
        Assert.Same(dimmer, light.Slider);
        Assert.Equal(20, light.Slider!.Value);

        // other controls (a light that can no longer dim): built again – the row keeps its state line
        light.Update(light.Entity with { CanDim = false, Brightness = null });
        Assert.Null(light.Slider);
        Assert.NotNull(light.Toggle);
        light.Update(light.Entity with { CanDim = true, Brightness = 40 });
        Assert.Equal(40, light.Slider!.Value);
        popup.CloseOnce();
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
        Assert.Equal(11, strip.Chips.Count);
        Assert.Equal(["23 %", "68 %", "↑ 23,8 Mbit/s ↓ 124,6 Mbit/s", "C: 69 % D: 26 %", "Build OK", "Licht an · 60 %", "21,5 °C · 2 Lichter an", "1,20 kW 3,40 kW -1,80 kW 76 %", "21,5 °C",
                "↑ 12,7 Mbit/s ↓ 186,4 Mbit/s", "Gäste an"],
            strip.Chips.Select(chip => chip.Text));
        // each its control: a curve, a bar, two values on top of each other, a bar per drive, a switch that is on
        Assert.NotNull(strip.Chips[0].Sparkline);
        Assert.Equal(1, strip.Chips[1].Bars!.Count);
        Assert.Equal(2, strip.Chips[2].ValueTexts.Count);
        Assert.Equal(2, strip.Chips[3].Bars!.Count);
        Assert.True(strip.Chips[5].Switch!.IsOn);
        // the speed of the FRITZ!Box: a curve per answer with both texts beside it; its guest network a switch that is on
        Assert.NotNull(strip.Chips[9].Sparkline);
        Assert.Equal(2, strip.Chips[9].ValueTexts.Count);
        Assert.True(strip.Chips[10].Switch!.IsOn);
        // one row of frames: every chip as high as the tallest (the two lines of the WAN), its content in the middle
        Assert.Single(strip.Chips.Select(chip => Math.Round(chip.Bounds.Height, 1)).Distinct());
        Assert.True(strip.Chips[0].Bounds.Height >= strip.Chips[2].DesiredSize.Height - 0.5);
        // a number keeps the width of the top of its scale ("100 %"): 68 % is not narrower
        Assert.True(strip.Chips[1].ValueTexts[0].MinWidth > strip.Chips[1].ValueTexts[0].DesiredSize.Width - 1);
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
        Assert.Equal(10, strip.Chips.Count);
        host.Close();
    }

    [AvaloniaFact]
    public void A_bar_with_too_little_room_shows_the_first_widgets_and_the_rest_behind_plus_n()
    {
        using var data = new TestData();
        SampleData.Create();
        var strip = new Bar.BarStrip { Dark = true };
        var host = new Window { Content = strip, SizeToContent = SizeToContent.Width, Height = 60 };
        host.Show();
        Settle(host, waitLonger: true);
        var natural = strip.NaturalWidth;
        Assert.True(natural > 500);
        Assert.False(strip.More.IsVisible);

        // room for about a third: the first widgets in their order, "+n" for the others
        strip.Fit(natural / 3);
        Settle(host);
        var shown = strip.Chips.Where(chip => chip.IsVisible).ToList();
        Assert.NotEmpty(shown);
        Assert.Equal(strip.Chips.Take(shown.Count), shown);
        Assert.True(strip.More.IsVisible);
        Assert.Equal(11 - shown.Count, strip.Overflow.Count);
        Assert.Equal(11 - shown.Count, ((Bar.MoreChip)strip.More).Count);
        Assert.True(host.Bounds.Width <= natural / 3 + 1, $"{host.Bounds.Width} > {natural / 3}");
        Assert.Equal(natural, strip.NaturalWidth, precision: 3);
        var more = new List<int>();
        strip.MoreClicked += (_, _) => more.Add(strip.Overflow.Count);
        var center = strip.More.TranslatePoint(new Point(strip.More.Bounds.Width / 2, strip.More.Bounds.Height / 2), host)!.Value;
        host.MouseDown(center, MouseButton.Left);
        host.MouseUp(center, MouseButton.Left);
        Assert.Equal([11 - shown.Count], more);
        Save(host, "bar-more");

        // the window "more": the hidden widgets, live, one below the other
        var window = new Bar.MoreWindow(strip.Overflow.Select(widget => widget.Id).ToList());
        window.Show();
        Settle(window, waitLonger: true);
        Assert.Equal(strip.Overflow.Select(widget => widget.Name), window.Strip.Chips.Select(chip => chip.Widget!.Name));
        Save(window, "bar-more-window");
        window.Close();

        // room again: every widget, no "+n"
        strip.Fit(double.PositiveInfinity);
        Settle(host);
        Assert.All(strip.Chips, chip => Assert.True(chip.IsVisible));
        Assert.False(strip.More.IsVisible);
        Assert.Empty(strip.Overflow);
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
        Assert.Equal(11, page.Preview.WindowsStrip.Chips.Count);
        page.StyleBox.SelectedIndex = (int)WidgetStyle.Plain;
        page.FontSizeSlider.Value = 14;
        Settle(window, waitLonger: true);
        Assert.Equal((WidgetStyle.Plain, 14.0), (SettingsService.Get().Style, SettingsService.Get().FontSize));
        Assert.Equal(new Thickness(0), page.Preview.WindowsStrip.Chips[0].BorderThickness);

        // the place: one click – the preview shows the widgets on that side of the programs
        Assert.False(page.Preview.ShowsLeft);
        page.PlacementChoices[(int)BarPlacement.TaskbarLeft].IsChecked = true;
        Settle(window, waitLonger: true);
        Assert.Equal(BarPlacement.TaskbarLeft, SettingsService.Get().Placement);
        Assert.True(page.Preview.ShowsLeft);
        page.OffsetSlider.Value = 120;
        Settle(window, waitLonger: true);
        Assert.Equal(120, SettingsService.Get().PlacementOffset);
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
            Assert.Equal("11 Widgets aktiv", window.StatusLine);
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

            Assert.Equal(12, window.WidgetsPage.Table.Items.Count);
            Assert.Equal(4, window.ConnectionsPage.Table.Items.Count);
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
    public void The_entity_picker_searches_filters_and_takes_an_entity_and_the_form_offers_attributes_domains_and_states()
    {
        using var data = new TestData();
        var home = data.AddHomeAssistant();
        var window = Open();
        window.ShowNewWidget(Inputs.Widget("Licht", Inputs.Entity(home.Id, "light.kueche")));
        Settle(window, waitLonger: true);
        var form = window.WidgetsPage.Form;
        form.Tabs.SelectedIndex = 1;
        Settle(window);
        var editor = form.ValueEditors[0];

        // the chosen entity as a row: name, id, state, room
        WaitUntil(window, () => editor.ChosenEntityRow is not null);
        Assert.Equal(["Küche", "light.kueche", "an", "Küche"], TextsOf(editor.ChosenEntityRow!));

        // the picker: grouped by room, those in none last, the chosen one is the current one
        var picker = OpenPicker(window, editor, editor.PickEntityButton);
        Assert.Equal("Entität auswählen", picker.Title);
        Assert.Equal("light.kueche", picker.Current);
        Assert.Equal(["Küche", "Wohnzimmer", "Ohne Raum"], picker.Groups);
        Assert.Equal("", picker.Note);
        Assert.Equal(data.Server.States.Count, picker.Shown.Count);
        Save(picker, "entity-picker");

        // a kind: only the lights, the chips count what the search and the room leave
        Click(picker.TypeChip(EntityType.Light));
        Settle(picker);
        Assert.Equal(["light.bad", "light.flur", "light.kueche", "light.wohnzimmer"], picker.Shown.Select(entity => entity.EntityId).Order());
        Assert.True(picker.TypeChip(EntityType.Light).IsChecked);
        Assert.False(picker.TypeChip(null).IsChecked);
        Assert.False(picker.TypeChip(EntityType.Cover).IsVisible);

        // a room
        picker.RoomBox.SelectedItem = picker.RoomBox.Items.Cast<object>().Single(item => item.ToString() == "Ohne Raum");
        Settle(picker);
        Assert.Equal(["light.bad", "light.flur"], picker.Shown.Select(entity => entity.EntityId));
        picker.RoomBox.SelectedIndex = 0;
        Click(picker.TypeChip(null));

        // words in any order; the arrows move, Enter takes
        picker.SearchBox.Text = "sensor wohnzimmer";
        Settle(picker);
        Assert.Equal(["Luftfeuchte", "Wohnzimmer Temperatur"], picker.Shown.Select(entity => entity.Name));
        picker.SearchBox.Text = "licht wohn";
        Settle(picker);
        Assert.Equal(["light.wohnzimmer"], picker.Shown.Select(entity => entity.EntityId));
        picker.SearchBox.Text = "wohnzimmer";
        Settle(picker);
        var first = picker.Current;
        picker.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        Settle(picker);
        Assert.NotEqual(first, picker.Current);
        picker.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
        Settle(picker);
        Assert.Equal(first, picker.Current);
        picker.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        WaitUntil(window, () => editor.OpenPicker is null);
        Assert.Equal(first, editor.EntityBox.Text);
        Assert.Equal([first], form.Read().Values[0].HomeAssistant.Entities);

        // Esc closes without taking anything; a double click takes
        picker = OpenPicker(window, editor, editor.PickEntityButton);
        picker.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        WaitUntil(window, () => editor.OpenPicker is null);
        Assert.Equal(first, editor.EntityBox.Text);
        picker = OpenPicker(window, editor, editor.PickEntityButton);
        picker.SearchBox.Text = "heizung";
        Settle(picker);
        DoubleClick(picker, Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(picker).OfType<ListBoxItem>().Single(item => item.IsHitTestVisible));
        WaitUntil(window, () => editor.OpenPicker is null);
        Assert.Equal("climate.wohnzimmer", editor.EntityBox.Text);

        // typing the id still works; the attributes of the entity with their values now
        editor.EntityBox.Text = "climate.wohnzimmer";
        Settle(window);
        Assert.Equal(["Heizung", "climate.wohnzimmer", "heizt · 21,5 °C", "Wohnzimmer"], TextsOf(editor.ChosenEntityRow!));
        Assert.Contains(new EntityAttribute("current_temperature", "21.5"), editor.AttributeBox.Items.OfType<EntityAttribute>());
        editor.AttributeBox.SelectedItem = editor.AttributeBox.Items.OfType<EntityAttribute>().Single(attribute => attribute.Name == "current_temperature");
        Settle(window);
        Assert.Equal("current_temperature", form.Read().Values[0].HomeAssistant.Attribute);
        editor.AttributeBox.Text = "hvac_modes";
        Assert.Equal("hvac_modes", form.Read().Values[0].HomeAssistant.Attribute);
        editor.EntityBox.Text = "sensor.gibt_es_nicht";
        Settle(window);
        Assert.StartsWith("„sensor.gibt_es_nicht“ kennt Home Assistant nicht", TextsOf(editor.ChosenEntityRow!).Single());

        // Count: the domains present with their counts, the states seen in the domain
        editor.ModeBox.SelectedIndex = (int)HomeAssistantMode.Count;
        Settle(window);
        Assert.Equal(["light", "sensor", "climate", "switch"], editor.DomainBox.Items.OfType<DomainChoice>().Select(choice => choice.Domain));
        Assert.Equal("Lichter (light) – 4", Texts.DomainLine(Assert.IsType<DomainChoice>(editor.DomainBox.SelectedItem)));
        Assert.Equal([new StateChoice("on", 3), new StateChoice("off", 1)], editor.CountedStateBox.Items.OfType<StateChoice>());
        editor.DomainBox.SelectedItem = editor.DomainBox.Items.OfType<DomainChoice>().Single(choice => choice.Domain == "switch");
        Settle(window);
        Assert.Equal(["unavailable"], editor.CountedStateBox.Items.OfType<StateChoice>().Select(choice => choice.State));
        editor.CountedStateBox.Text = "unavailable";
        var counted = form.Read().Values[0].HomeAssistant;
        Assert.Equal(("switch", "unavailable"), (counted.Domain, counted.CountedState));
        window.Close();
    }

    [AvaloniaFact]
    public void The_entity_picker_takes_several_entities_for_a_sum_as_chips_and_a_room_from_its_cards()
    {
        using var data = new TestData();
        var home = data.AddHomeAssistant();
        var window = Open(1180, 1300);
        window.ShowNewWidget(Inputs.Widget("Leistung", Inputs.HomeAssistant(home.Id, new() { Mode = HomeAssistantMode.Sum, Entities = ["sensor.buero_leistung"] })));
        Settle(window, waitLonger: true);
        var form = window.WidgetsPage.Form;
        form.Tabs.SelectedIndex = 1;
        Settle(window);
        var editor = form.ValueEditors[0];
        WaitUntil(window, () => editor.Catalog is not null);
        Assert.Equal(["sensor.buero_leistung"], editor.EntityChips.Select(chip => Avalonia.Automation.AutomationProperties.GetName(chip)));
        Assert.False(editor.EntitiesBox.IsVisible);

        // several: ticked boxes, the ones of the value already ticked
        var picker = OpenPicker(window, editor, editor.PickEntitiesButton);
        Assert.Equal(["sensor.buero_leistung"], picker.Checked);
        picker.SearchBox.Text = "leistung";
        Settle(picker);
        Assert.Equal(2, picker.Shown.Count);
        picker.Toggle("sensor.tv_leistung");
        Assert.Equal(2, Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(picker).OfType<CheckBox>().Count(box => box.IsChecked == true));
        Click(picker.TakeButton);
        WaitUntil(window, () => editor.OpenPicker is null);
        Assert.Equal(["sensor.buero_leistung", "sensor.tv_leistung"], form.Read().Values[0].HomeAssistant.Entities);
        Assert.Equal(2, editor.EntityChips.Count);
        Save(window, "entity-chips");

        // a chip goes with its button; the text is still there to edit
        var remove = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(editor.EntityChips[0]).OfType<Button>().Single();
        Assert.Equal("Büro Leistung entfernen", Avalonia.Automation.AutomationProperties.GetName(remove));
        Click(remove);
        Settle(window);
        Assert.Equal(["sensor.tv_leistung"], form.Read().Values[0].HomeAssistant.Entities);
        editor.EntitiesAsTextBox.IsChecked = true;
        Settle(window);
        Assert.True(editor.EntitiesBox.IsVisible);
        Assert.Equal("sensor.tv_leistung", editor.EntitiesBox.Text);

        // a room: cards with what is in them, searchable by what is in them
        editor.ModeBox.SelectedIndex = (int)HomeAssistantMode.Area;
        Settle(window);
        picker = OpenPicker(window, editor, editor.PickAreaButton);
        Assert.Equal(["Küche", "Wohnzimmer"], picker.ShownRooms.Select(room => room.Name));
        Assert.Contains("1 Licht, an · 21,5 °C", TextsOf(picker));
        Assert.Contains("4 Entitäten", TextsOf(picker));
        picker.SearchBox.Text = "heizung";
        Settle(picker);
        Assert.Equal(["Wohnzimmer"], picker.ShownRooms.Select(room => room.Name));
        picker.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        WaitUntil(window, () => editor.OpenPicker is null);
        Assert.Equal("Wohnzimmer", form.Read().Values[0].HomeAssistant.Area);
        Assert.Equal(["Wohnzimmer", "1 Licht, an · 21,5 °C", "4 Entitäten"], TextsOf(editor.ChosenAreaRow!));
        window.Close();
    }

    [AvaloniaFact]
    public void Without_the_template_api_the_picker_works_without_rooms_and_says_so()
    {
        using var data = new TestData();
        data.Server.TemplatesForbidden = true;
        var home = data.AddHomeAssistant();
        var window = Open();
        window.ShowNewWidget(Inputs.Widget("Licht", Inputs.Entity(home.Id, "light.kueche")));
        Settle(window, waitLonger: true);
        var form = window.WidgetsPage.Form;
        form.Tabs.SelectedIndex = 1;
        Settle(window);
        var editor = form.ValueEditors[0];
        WaitUntil(window, () => editor.ChosenEntityRow is not null);
        Assert.Equal(["Küche", "light.kueche", "an"], TextsOf(editor.ChosenEntityRow!));
        var picker = OpenPicker(window, editor, editor.PickEntityButton);
        Assert.StartsWith("Ohne Räume: ", picker.Note);
        Assert.Empty(picker.Groups);
        Assert.False(picker.RoomBox.IsEnabled);
        Assert.Equal(data.Server.States.Count, picker.Shown.Count);
        picker.Close();
        WaitUntil(window, () => editor.OpenPicker is null);

        editor.ModeBox.SelectedIndex = (int)HomeAssistantMode.Area;
        Settle(window);
        Assert.StartsWith("Ohne Räume: ", TextsOf(editor.ChosenAreaRow!).Single());
        window.Close();
    }

    /// <summary>Clicks "Auswählen …" and waits for the picker to show.</summary>
    private static Dialogs.EntityPickerDialog OpenPicker(Window window, ValueEditor editor, Button button)
    {
        Click(button);
        WaitUntil(window, () => editor.OpenPicker is { IsVisible: true });
        var picker = editor.OpenPicker!;
        Settle(picker, waitLonger: true);
        return picker;
    }

    private static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    /// <summary>Two clicks of the mouse in the middle of a control, quickly one after the other.</summary>
    private static void DoubleClick(Window window, Control control)
    {
        // the second press is the double click: the picker may close on it (then there is nothing to release)
        var closed = false;
        window.Closed += (_, _) => closed = true;
        var middle = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        for (var click = 0; click < 2 && !closed; click++)
        {
            window.MouseDown(middle, MouseButton.Left);
            if (!closed)
            {
                window.MouseUp(middle, MouseButton.Left);
            }
        }
    }

    /// <summary>The texts shown in a control, in their order.</summary>
    private static List<string> TextsOf(Visual root) =>
        new[] { root }.Concat(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root)).OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible && text.Text is { Length: > 0 })
            .Select(text => text.Text!)
            .ToList();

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
        Assert.Contains(entries, entry => entry.Role == MatTrayRole.Own && entry.Text == "UniFi WAN-Bandbreite: ↑ 23,8 Mbit/s ↓ 124,6 Mbit/s");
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

    [AvaloniaFact]
    public void The_window_starts_where_it_was_and_centred_in_its_default_size_when_that_is_off_the_screens()
    {
        using var data = new TestData();
        var probe = new MainWindow();
        var screen = probe.ScreenAreas().Single(area => area.IsPrimary);
        probe.Close();

        // on the screen: where it was, and a move, a resize and maximising are remembered
        SettingsService.Remember(settings => settings with { WindowX = screen.X + 30, WindowY = screen.Y + 20, WindowWidth = 900, WindowHeight = 600 });
        var window = new MainWindow();
        window.ShowFromTray();
        Settle(window);
        Assert.Equal(new PixelPoint(screen.X + 30, screen.Y + 20), window.Position);
        Assert.Equal((900d, 600d), (window.Width, window.Height));
        window.Position = new PixelPoint(screen.X + 50, screen.Y + 40);
        window.Width = 1000;
        Settle(window);
        window.CapturePlacement();
        window.WindowState = WindowState.Maximized;
        Settle(window);
        window.CapturePlacement();
        var saved = SettingsService.Get();
        Assert.Equal((screen.X + 50, screen.Y + 40, 1000d, 600d, "Maximized"), (saved.WindowX, saved.WindowY, saved.WindowWidth, saved.WindowHeight, saved.WindowMode));
        window.Close();

        // on a screen that is gone: maximised again, its normal bounds the default size centred on the primary screen
        SettingsService.Remember(settings => settings with { WindowX = screen.Right + 4000, WindowY = screen.Y, WindowWidth = 2400, WindowHeight = 1500 });
        var again = new MainWindow();
        var defaults = new AppSettings();
        var height = Math.Min(defaults.WindowHeight, screen.Height / screen.Scaling);
        Assert.Equal(WindowState.Maximized, again.WindowState);
        Assert.Equal((defaults.WindowWidth, height), (again.Width, again.Height));
        Assert.True(MatWindowPlacement.IsVisible(again.Position.X, again.Position.Y, again.Width, again.Height, [screen]));

        // normal and off the screens: centred in the default size
        SettingsService.Remember(settings => settings with { WindowMode = "Normal" });
        var normal = new MainWindow();
        Assert.Equal(WindowState.Normal, normal.WindowState);
        Assert.Equal((defaults.WindowWidth, height), (normal.Width, normal.Height));
        Assert.Equal(screen.X + ((screen.Width - (int)Math.Round(defaults.WindowWidth * screen.Scaling)) / 2), normal.Position.X);
        again.Close();
        normal.Close();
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
