using System.Text.Json;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;
using ThixBar.Core.Platform.Windows;
using static ThixBar.Tests.Inputs;

namespace ThixBar.Tests;

/// <summary>
/// The business layer: the rules of widgets (values, look, actions) and data sources, the templates, the composing of readings (values, segments,
/// colours, thresholds, widths, numbers), the colours (theme and own), the upgrade of widgets of 0.1, the JSON paths, the output of scripts, every
/// source against <see cref="FakeServer"/> and the values of a computer from the test (several values sharing one request, every drive, a room),
/// the controls of Home Assistant and its dashboard, the FRITZ!Box (SOAP, digest, UPnP and TR-064, the guest network), the trust of scripts, the
/// actions, the policies and the engine.
/// </summary>
public sealed class CoreTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    // ---- Widgets and data sources ----------------------------------------------------------------------------------------

    [Fact]
    public void A_widget_needs_a_free_name_values_and_what_each_source_needs_and_errors_name_their_field()
    {
        Field("Name", () => WidgetService.Create(Widget(" ")));
        WidgetService.Create(Widget("CPU"));
        Field("Name", () => WidgetService.Create(Widget("cpu")));
        Field("IntervalSeconds", () => WidgetService.Create(Widget("Schnell") with { IntervalSeconds = 0 }));
        Field("Values", () => WidgetService.Create(new WidgetInput { Name = "Leer" }));
        Field("Values", () => WidgetService.Create(Widget("Viele", Enumerable.Range(0, 9).Select(_ => Cpu()).ToArray())));
        Field("Value0.Connection", () => WidgetService.Create(Widget("HA", Entity(Guid.Empty, "light.a"))));
        var home = _data.AddHomeAssistant();
        Field("Value0.Entities", () => WidgetService.Create(Widget("HA", HomeAssistant(home.Id, new() { Mode = HomeAssistantMode.State }))));
        Field("Value0.Entities", () => WidgetService.Create(Widget("HA", Entity(home.Id, "Licht Küche"))));
        Field("Value0.Domain", () => WidgetService.Create(Widget("HA", HomeAssistant(home.Id, new() { Mode = HomeAssistantMode.Count, Domain = "Licht!" }))));
        Field("Value0.Area", () => WidgetService.Create(Widget("HA", HomeAssistant(home.Id, new() { Mode = HomeAssistantMode.Area }))));
        Field("Value1.WebUrl", () => WidgetService.Create(Widget("Web", Cpu(), Web(new() { Url = "ftp://x" }))));
        Field("Value0.JsonPath", () => WidgetService.Create(Widget("Web", Web(new() { Url = "https://api.test/status", JsonPath = "data..x" }))));
        Field("WebSecret", () => WidgetService.Create(Widget("Web", Web(new() { Url = "https://api.test/secret", HeaderName = "X-Api-Key" }))));
        Field("Value0.Script", () => WidgetService.Create(Widget("Skript", Script(""))));
        Field("Value0.PingHost", () => WidgetService.Create(Widget("Ping", Ping("a b"))));
        Field("Value0.TimeZone", () => WidgetService.Create(Widget("Uhr", Clock("HH:mm", "Mars/Olympus"))));
        Field("Value0.Thresholds", () => WidgetService.Create(Widget("Schwelle", Cpu(new() { WarningAbove = 90, CriticalAbove = 80 }))));
        Field("Value0.Scale", () => WidgetService.Create(Widget("Skala", Cpu(new() { Min = 10, Max = 5 }))));
        Field("Value0.MinWidth", () => WidgetService.Create(Widget("Breit", Cpu(new() { MinWidth = 25 }))));
        Field("Visual", () => WidgetService.Create(Widget("Schalter") with { Look = new() { Visual = WidgetVisual.Switch } }));
        Field("Chart", () => WidgetService.Create(Widget("Kurve") with { Look = new() { Visual = WidgetVisual.Graph, ChartWidth = 5 } }));
        Field("Click", () => WidgetService.Create(Widget("Klick") with { Click = new() { Kind = ActionKind.OpenUrl, Target = "javascript:alert(1)" } }));
        Field("Click", () => WidgetService.Create(Widget("Klick") with { Click = new() { Kind = ActionKind.ToggleEntity } }));
        Field("QuickActions", () => WidgetService.Create(Widget("Aktion") with { QuickActions = [new() { Kind = ActionKind.Refresh }] }));
        Field("QuickActions", () => WidgetService.Create(Widget("Dienst") with { QuickActions = [new() { Kind = ActionKind.HomeAssistantService, Label = "x", Target = "toggle" }] }));
        Field("QuickActions", () => WidgetService.Create(Widget("Dashboard", Entity(home.Id, "light.bad")) with
        {
            QuickActions = [new() { Kind = ActionKind.HomeAssistantDashboard, Label = "Dashboard", Target = "lovelace/0", Width = 100 }],
        }));
        Assert.Single(WidgetService.List());
    }

    [Fact]
    public void Widgets_keep_the_order_of_the_bar_and_move_duplicate_pause_and_hide_on_this_computer_only()
    {
        var a = WidgetService.Create(Widget("A"));
        var b = WidgetService.Create(Widget("B"));
        var c = WidgetService.Create(Widget("C"));
        Assert.Equal(["A", "B", "C"], WidgetService.List().Select(widget => widget.Name));

        WidgetService.Move(c.Id, -1);
        Assert.Equal(["A", "C", "B"], WidgetService.List().Select(widget => widget.Name));
        WidgetService.MoveTo(b.Id, 0);
        Assert.Equal(["B", "A", "C"], WidgetService.List().Select(widget => widget.Name));

        var copy = WidgetService.Duplicate(a.Id);
        Assert.Equal("A (Kopie)", copy.Name);
        Assert.Equal(["B", "A", "A (Kopie)", "C"], WidgetService.List().Select(widget => widget.Name));
        Assert.Equal("A (Kopie 2)", WidgetService.Duplicate(a.Id).Name);
        Assert.Equal(JsonSerializer.Serialize(a.Values), JsonSerializer.Serialize(copy.Values));

        WidgetService.SetEnabled(b.Id, false);
        WidgetService.SetHiddenHere(c.Id, true);
        Assert.Equal(["A", "A (Kopie 2)", "A (Kopie)"], WidgetService.Shown().Select(widget => widget.Name).Order());
        Assert.Contains(c.Id, SettingsService.Get().HiddenWidgets);
        Assert.DoesNotContain("hidden", BarStore.ReadData(EntityKind.Widget, c.Id)!, StringComparison.OrdinalIgnoreCase);
        WidgetService.SetHiddenHere(c.Id, false);
        Assert.Contains(WidgetService.Shown(), widget => widget.Id == c.Id);

        var windowsOnly = WidgetService.Create(Widget("Nur Windows") with { Platforms = WidgetPlatforms.Windows });
        Assert.Equal(OperatingSystem.IsWindows(), WidgetService.Shown().Any(widget => widget.Id == windowsOnly.Id));

        WidgetService.Delete(c.Id);
        Assert.DoesNotContain(WidgetService.List(), widget => widget.Id == c.Id);
        Assert.Throws<BusinessException>(() => WidgetService.Delete(c.Id));
    }

    [Fact]
    public void A_data_source_keeps_its_secret_on_this_computer_and_cannot_go_while_widgets_read_from_it_or_act_on_it()
    {
        Field("Url", () => ConnectionService.Create(new ConnectionInput { Name = "HA", Kind = ConnectionKind.HomeAssistant, Url = "homeassistant" }));
        Field("Secret", () => ConnectionService.Create(new ConnectionInput { Name = "HA", Kind = ConnectionKind.HomeAssistant, Url = "http://ha.test:8123" }));
        Field("UserName", () => ConnectionService.Create(new ConnectionInput { Name = "UniFi", Kind = ConnectionKind.UniFi, Url = "https://unifi.test", Secret = "x" }));
        Field("Site", () => ConnectionService.Create(new ConnectionInput { Name = "UniFi", Kind = ConnectionKind.UniFi, Url = "https://unifi.test", UserName = "a", Secret = "x", Site = "mein standort" }));

        var home = _data.AddHomeAssistant();
        Assert.True(home.HasSecret);
        var json = BarStore.ReadData(EntityKind.Connection, home.Id)!;
        Assert.DoesNotContain(FakeServer.HomeAssistantToken, json, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeServer.HomeAssistantToken, File.ReadAllText(Path.Combine(_data.Folder, "settings.json")), StringComparison.Ordinal);
        Assert.Equal("", ConnectionService.ToInput(home).Secret);
        Field("Name", () => ConnectionService.Create(new ConnectionInput { Name = "zuhause", Kind = ConnectionKind.Web, Url = "https://api.test" }));

        // an update with an empty secret keeps it, "forget" removes it (then an update needs a new one)
        ConnectionService.Update(home.Id, ConnectionService.ToInput(home) with { Name = "Daheim" });
        Assert.Equal(FakeServer.HomeAssistantToken, ConnectionService.SecretOf(home.Id));
        Field("Secret", () => ConnectionService.Update(home.Id, ConnectionService.ToInput(home) with { ForgetSecret = true }));

        // one data source for many values: a widget reading it, another only opening its dashboard
        var widget = WidgetService.Create(Widget("Lichter", HomeAssistant(home.Id, new() { Mode = HomeAssistantMode.Count })));
        var dashboard = WidgetService.Create(Widget("Dashboard") with { Click = new() { Kind = ActionKind.HomeAssistantDashboard, ConnectionId = home.Id } });
        Assert.True(WidgetService.UsesConnection(dashboard, home.Id));
        var refused = Assert.Throws<BusinessException>(() => ConnectionService.Delete(home.Id));
        Assert.Contains("„Lichter“", refused.Message, StringComparison.Ordinal);
        WidgetService.Delete(widget.Id);
        Assert.Throws<BusinessException>(() => ConnectionService.Delete(home.Id));
        WidgetService.Delete(dashboard.Id);
        ConnectionService.Delete(home.Id);
        Assert.Empty(ConnectionService.List());
        Assert.Null(SecretService.Read(ConnectionService.SecretKey(home.Id)));
    }

    [Fact]
    public async Task The_test_of_a_data_source_says_what_it_found_before_it_is_saved()
    {
        var found = await ConnectionService.TestAsync(new ConnectionInput { Name = "HA", Kind = ConnectionKind.HomeAssistant, Url = "http://ha.test:8123", Secret = FakeServer.HomeAssistantToken }, null);
        Assert.Equal("Verbunden mit Zuhause · Home Assistant 2026.11.2 · 10 Entitäten", found);
        var unifi = await ConnectionService.TestAsync(new ConnectionInput
        {
            Name = "UniFi", Kind = ConnectionKind.UniFi, Url = "https://unifi.test", UserName = FakeServer.UniFiUser, Secret = FakeServer.UniFiPassword,
        }, null);
        Assert.Equal("Verbunden mit UniFi Network · Standort default · 4 Bereiche · WAN ok", unifi);
        var wrong = await Assert.ThrowsAsync<SourceException>(() => ConnectionService.TestAsync(new ConnectionInput
        {
            Name = "UniFi", Kind = ConnectionKind.UniFi, Url = "https://unifi.test", UserName = FakeServer.UniFiUser, Secret = "falsch",
        }, null));
        Assert.Contains("Benutzer oder Passwort", wrong.Message, StringComparison.Ordinal);
        Assert.Empty(ConnectionService.List());
    }

    [Fact]
    public void Every_template_makes_a_valid_widget_and_takes_the_first_data_source_of_its_kind_for_every_value()
    {
        Assert.True(TemplateService.All.Count >= 30);
        Assert.Equal(TemplateService.All.Count, TemplateService.All.Select(template => template.Id).Distinct().Count());
        Assert.All(TemplateService.All, template => Assert.Contains(template.Category, TemplateService.Categories));
        Assert.Contains(TemplateService.All, template => template.Widget.Values.Count > 1);
        Assert.All(Enum.GetValues<WidgetVisual>(), visual => Assert.Contains(TemplateService.All, template => template.Widget.Look.Visual == visual));
        var home = _data.AddHomeAssistant();
        var unifi = _data.AddUniFi();
        var fritzBox = _data.AddFritzBox();
        foreach (var template in TemplateService.All)
        {
            var input = TemplateService.InputFor(template);
            var widget = WidgetService.Create(input);
            Assert.Equal(template.Id, widget.TemplateId);
            Assert.Equal(1, TemplateService.UsedBy(template.Id));
        }

        var wan = WidgetService.List().Single(widget => widget.TemplateId == "unifi-wan");
        Assert.Equal([unifi.Id, unifi.Id], wan.Values.Select(value => value.UniFi.ConnectionId));
        Assert.Equal("https://unifi.test", wan.QuickActions.Single(action => action.Kind == ActionKind.OpenUrl).Target);
        Assert.All(WidgetService.List().Single(widget => widget.TemplateId == "ha-sensors").Values, value => Assert.Equal(home.Id, value.HomeAssistant.ConnectionId));
        var speed = WidgetService.List().Single(widget => widget.TemplateId == "fritz-speed");
        Assert.Equal([fritzBox.Id], speed.Values.Select(value => value.FritzBox.ConnectionId));
        Assert.Equal("http://fritz.test", speed.QuickActions.Single(action => action.Kind == ActionKind.OpenUrl).Target);
        var guest = WidgetService.List().Single(widget => widget.TemplateId == "fritz-guest");
        Assert.Equal((ActionKind.FritzBoxGuestNetwork, "toggle", WidgetVisual.Switch), (guest.Click.Kind, guest.Click.Target, guest.Look.Visual));
        Assert.Equal(["on", "off"], guest.QuickActions.Select(action => action.Target));
        Assert.Equal(4, TemplateService.All.Count(template => template.Category == TemplateService.FritzBoxCategory));

        // a second widget from the same template gets a free name
        Assert.Equal("CPU 2", TemplateService.InputFor(TemplateService.Find("cpu-load")!).Name);
    }

    // ---- Readings, colours, upgrade, numbers, paths, script output ---------------------------------------------------------

    [Fact]
    public void A_reading_has_every_value_in_its_colour_and_thresholds_turn_a_value_amber_or_red()
    {
        var widget = WidgetService.Preview(Widget("WAN",
                Computer(SystemMetric.Network, label: "Download", look: new() { Format = "↓ {value} {unit}", Color = WidgetColor.Green, WarningAbove = 100, CriticalAbove = 200 }),
                Computer(SystemMetric.NetworkUp, label: "Upload", look: new() { Format = "↑ {value} {unit}", Color = WidgetColor.Blue }))
            with { Look = new() { Label = "WAN" } }, null);
        IReadOnlyList<ValueResult> Results(double down) =>
        [
            new(widget.Values[0], [new SourceValue { Value = down, Unit = "Mbit/s", DefaultDecimals = 1 }]),
            new(widget.Values[1], [new SourceValue { Value = 23.8, Unit = "Mbit/s", DefaultDecimals = 1 }]),
        ];

        var reading = WidgetFormat.Compose(widget, Results(124.56), AppClock.UtcNow);
        Assert.Equal(["WAN", "↓ 124,6 Mbit/s", "↑ 23,8 Mbit/s"], reading.Segments.Select(segment => segment.Text));
        Assert.Equal([WidgetColor.Default, WidgetColor.Amber, WidgetColor.Blue], reading.Segments.Select(segment => segment.Color));
        Assert.Equal(WidgetStatus.Warning, reading.Status);
        Assert.Equal("WAN ↓ 124,6 Mbit/s ↑ 23,8 Mbit/s", reading.Text);
        Assert.Equal(["Download", "Upload"], reading.Values.Select(value => value.Label));
        Assert.Equal((124.56, 23.8), (reading.Value!.Value, reading.Value2!.Value));
        Assert.Equal(WidgetStatus.Critical, WidgetFormat.Compose(widget, Results(250), AppClock.UtcNow).Status);
        Assert.Equal(WidgetColor.Green, WidgetFormat.Compose(widget, Results(50), AppClock.UtcNow).Segments[1].Color);

        // an own format, no unit, fixed decimals; low is bad (battery); the width of the top of the scale
        var battery = WidgetService.Preview(Widget("Akku", Computer(SystemMetric.Battery, look: new() { Format = "{value}{unit} Akku", ShowUnit = false, Decimals = 0, WarningAbove = 25, CriticalAbove = 10, LowIsBad = true })), null);
        var low = WidgetFormat.Compose(battery, [new(battery.Values[0], [new SourceValue { Value = 9.4, Unit = "%", Max = 100 }])], AppClock.UtcNow);
        Assert.Equal(("9 Akku", WidgetStatus.Critical, "100 Akku"), (low.Text, low.Status, low.Values[0].WidestText));
        var cpu = WidgetService.Preview(Widget("CPU", Cpu(new() { MinWidth = 4 })), null);
        var load = WidgetFormat.Compose(cpu, [new(cpu.Values[0], [new SourceValue { Value = 7, Unit = "%", Max = 100 }])], AppClock.UtcNow).Values[0];
        Assert.Equal(("7 %", "100 %", 4, 0.0, 100.0), (load.Text, load.WidestText, load.MinWidth, load.Min, load.Max!.Value));

        // one value fails: the others stay, the widget turns amber and says why; all fail: a dash each, the reason
        var half = WidgetFormat.Compose(widget, [Results(50)[0], new(widget.Values[1], [], "Keine Antwort vom Adapter")], AppClock.UtcNow);
        Assert.Equal(("WAN ↓ 50,0 Mbit/s –", WidgetStatus.Warning), (half.Text, half.Status));
        Assert.Contains("Upload: Keine Antwort vom Adapter", half.Tooltip, StringComparison.Ordinal);
        var failed = WidgetFormat.Failed(widget, "Keine Verbindung", AppClock.UtcNow);
        Assert.Equal(("WAN – –", WidgetStatus.Error, "WAN: Keine Verbindung"), (failed.Text, failed.Status, failed.Tooltip));
    }

    [Fact]
    public void Colours_are_of_the_theme_or_picked_and_read_from_words_hex_and_the_numbers_of_version_0_1()
    {
        Assert.Equal(WidgetColor.Default, default(WidgetColor));
        Assert.True(WidgetColor.Default.IsDefault);
        Assert.True(WidgetColor.TryParse("grün", out var green) && green == WidgetColor.Green);
        Assert.True(WidgetColor.TryParse("#f80", out var orange) && orange.Key == "#FF8800" && orange.IsCustom);
        Assert.True(WidgetColor.TryParse("#80FF8800", out var glass) && glass.TryGetRgb(out var red, out _, out _, out var alpha) && (red, alpha) == (255, 128));
        Assert.True(WidgetColor.TryParse("#FFFF8800", out var opaque) && opaque.Key == "#FF8800");
        Assert.False(WidgetColor.TryParse("#12", out _));
        Assert.Equal("#0A1B2C", WidgetColor.FromRgb(10, 27, 44).Key);
        Assert.Equal(WidgetColor.Teal, ScriptRunner.ColorByName("Türkis"));

        var look = new WidgetLook { IconColor = WidgetColor.FromRgb(255, 136, 0), Background = WidgetColor.None, TextColor = WidgetColor.Green };
        var json = JsonSerializer.Serialize(look, BarStore.Json);
        Assert.Contains("\"iconColor\":\"#FF8800\"", json, StringComparison.Ordinal);
        Assert.Equal(look, JsonSerializer.Deserialize<WidgetLook>(json, BarStore.Json));
        Assert.Equal(WidgetColor.Accent, JsonSerializer.Deserialize<WidgetLook>("""{"iconColor":1}""", BarStore.Json)!.IconColor);
        Assert.Equal(WidgetColor.Violet, JsonSerializer.Deserialize<WidgetLook>("""{"iconColor":"Violet"}""", BarStore.Json)!.IconColor);
    }

    [Fact]
    public void A_widget_of_version_0_1_becomes_values_download_and_upload_its_format_groups_and_its_curve()
    {
        var id = Guid.NewGuid();
        var network = $$"""
            {"id":"{{id}}","name":"Netz","isEnabled":true,"position":3,"platforms":"All","source":"System","templateId":"network",
             "system":{"metric":"Network","target":""},"homeAssistant":{"connectionId":"00000000-0000-0000-0000-000000000000","mode":"State","entities":[]},
             "look":{"icon":"arrow-up-down","showIcon":true,"label":"Netz","format":"","showUnit":true,"decimals":1,"iconColor":"Accent","valueColor":"Green",
                     "secondColor":"Blue","warningAbove":100,"criticalAbove":null,"lowIsBad":false,"showSparkline":true,"compact":true},
             "intervalSeconds":2,"click":{"kind":"ShowDetails"},"quickActions":[]}
            """;
        var widget = (Widget)BarStore.Deserialize(EntityKind.Widget, network)!;
        Assert.Equal((id, "Netz", 3, 2), (widget.Id, widget.Name, widget.Position, widget.IntervalSeconds));
        Assert.Equal([SystemMetric.Network, SystemMetric.NetworkUp], widget.Values.Select(value => value.System.Metric));
        Assert.Equal(["Download", "Upload"], widget.Values.Select(value => value.Label));
        Assert.Equal(["↓ {value} {unit}", "↑ {value} {unit}"], widget.Values.Select(value => value.Look.Format));
        Assert.Equal([WidgetColor.Green, WidgetColor.Blue], widget.Values.Select(value => value.Look.Color));
        Assert.Equal((100.0, (double?)null, 1), (widget.Values[0].Look.WarningAbove!.Value, widget.Values[1].Look.WarningAbove, widget.Values[0].Look.Decimals));
        Assert.Equal((WidgetVisual.Graph, 34, "Netz", true), (widget.Look.Visual, widget.Look.ChartWidth, widget.Look.Label, widget.Look.Compact));
        Assert.True(widget.Legacy);

        // a script of 0.1 that printed value2: one value, each answer its part of the format
        var script = (Widget)BarStore.Deserialize(EntityKind.Widget, """
            {"id":"7a1d0c52-2b0a-4f44-9d2d-0f2b6c1d1e22","name":"Klima","source":"Script","script":{"shell":"PowerShell","code":"x"},
             "look":{"format":"{value} °C|{value2} %","decimals":0}}
            """)!;
        Assert.Equal("{value} °C|{value} %", script.Values.Single().Look.Format);
        var climate = WidgetFormat.Compose(script, [new(script.Values[0], [new SourceValue { Value = 21 }, new SourceValue { Value = 55 }])], AppClock.UtcNow);
        Assert.Equal("21 °C 55 %", climate.Text);

        var web = """
            {"id":"6f1d0c52-2b0a-4f44-9d2d-0f2b6c1d1e11","name":"Wetter","source":"Web","web":{"url":"https://api.test/status","jsonPath":"count","secondJsonPath":"data.state"},
             "look":{"format":"{value} °C|{value2} km/h","valueColor":5}}
            """;
        var weather = (Widget)BarStore.Deserialize(EntityKind.Widget, web)!;
        Assert.Equal(["count", "data.state"], weather.Values.Select(value => value.Web.JsonPath));
        Assert.Equal(["{value} °C", "{value} km/h"], weather.Values.Select(value => value.Look.Format));
        Assert.Equal(WidgetColor.Red, weather.Values[0].Look.Color);
        Assert.Equal(WidgetVisual.Text, weather.Look.Visual);

        // a widget of today stays as it is
        var today = WidgetService.Create(Widget("Heute", Cpu(new() { Color = WidgetColor.FromRgb(1, 2, 3) })));
        var stored = BarStore.ReadData(EntityKind.Widget, today.Id)!;
        Assert.Equal(JsonSerializer.Serialize(today.Values, BarStore.Json), JsonSerializer.Serialize(((Widget)BarStore.Deserialize(EntityKind.Widget, stored)!).Values, BarStore.Json));
        Assert.False(today.Legacy);
    }

    [Fact]
    public void A_value_keeps_its_curve_when_a_drive_goes_or_another_value_fails()
    {
        var widget = WidgetService.Preview(Widget("Laufwerke", Computer(SystemMetric.Disk, "*"), Cpu()), null);
        var drives = WidgetFormat.Compose(widget,
        [
            new(widget.Values[0], [new SourceValue { Label = "C:", Value = 60 }, new SourceValue { Label = "D:", Value = 20 }]),
            new(widget.Values[1], [new SourceValue { Value = 7 }]),
        ], AppClock.UtcNow);
        Assert.Equal(["0:C:", "0:D:", "1"], drives.Values.Select(value => value.Key));
        Assert.Equal([0, 0, 1], drives.Values.Select(value => value.ValueIndex));
        var point = HistoryPoint.Of(drives);
        Assert.Equal((60.0, 20.0, 7.0), (point["0:C:"]!.Value, point["0:D:"]!.Value, point["1"]!.Value));

        // D: unplugged, then the drives fail: the processor's curve stays its own
        var onlyC = HistoryPoint.Of(WidgetFormat.Compose(widget, [new(widget.Values[0], [new SourceValue { Label = "C:", Value = 61 }]), new(widget.Values[1], [new SourceValue { Value = 8 }])], AppClock.UtcNow));
        Assert.Equal((8.0, (double?)null), (onlyC["1"]!.Value, onlyC["0:D:"]));
        var failed = WidgetFormat.Compose(widget, [new(widget.Values[0], [], "kaputt"), new(widget.Values[1], [new SourceValue { Value = 9 }])], AppClock.UtcNow);
        Assert.Equal(["0", "1"], failed.Values.Select(value => value.Key));
        Assert.Equal(9.0, HistoryPoint.Of(failed)["1"]!.Value);
    }

    [Fact]
    public async Task The_processor_load_is_measured_once_for_all_who_ask_at_the_same_time()
    {
        SystemStats.ForTests = null;
        var loads = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(SystemStats.CpuLoad)));
        Assert.All(loads, load => Assert.InRange(load, 0, 100));
        Assert.Single(loads.Distinct());
    }

    [Fact]
    public void Formats_of_0_1_are_split_by_their_placeholders()
    {
        Assert.Equal(("↓ {value} {unit}", "↑ {value} {unit}"), WidgetUpgrade.SplitFormat("↑ {value2} {unit}|↓ {value} {unit}"));
        Assert.Equal(("{value} /", "{value} {unit}"), WidgetUpgrade.SplitFormat("{value} / {value2} {unit}"));
        Assert.Equal(("CPU {value} %", ""), WidgetUpgrade.SplitFormat("CPU|{value} %"));
        Assert.Equal(("", ""), WidgetUpgrade.SplitFormat(""));
        Assert.Equal(("↓ {value} {unit}", "↑ {value} {unit}"), WidgetUpgrade.SplitFormat("↑ {value2} {unit} ↓ {value} {unit}"));
        Assert.Equal(("{value} °C", "{value} % /"), WidgetUpgrade.SplitFormat("{value2} % / {value} °C"));
    }

    [Theory]
    [InlineData("21.5", 21.5)]
    [InlineData("21,5 °C", 21.5)]
    [InlineData("-3", -3.0)]
    [InlineData("1.234,5", 1234.5)]
    [InlineData("1,234.5", 1234.5)]
    [InlineData("1.234.567", 1234567.0)]
    [InlineData("Temperatur: 19,0", 19.0)]
    public void Numbers_are_read_in_german_and_english(string text, double expected) => Assert.Equal(expected, WidgetFormat.ParseNumber(text));

    [Fact]
    public void Json_paths_name_one_value_by_names_and_indexes()
    {
        using var document = JsonDocument.Parse("""{"data":{"items":[{"value":1},{"value":21.5}],"Name with space":{"x":"y"}},"list":[1,2,3]}""");
        var root = document.RootElement;
        Assert.Equal(21.5, JsonPath.Select(root, "data.items[1].value")!.Value.GetDouble());
        Assert.Equal(21.5, JsonPath.Select(root, "$.data.items[-1].value")!.Value.GetDouble());
        Assert.Equal("y", JsonPath.Select(root, "data[\"Name with space\"].x")!.Value.GetString());
        Assert.Equal(3, JsonPath.Select(root, "list[2]")!.Value.GetInt32());
        Assert.Equal(1, JsonPath.Select(root, "DATA.ITEMS[0].VALUE")!.Value.GetInt32());
        Assert.Null(JsonPath.Select(root, "data.items[5]"));
        Assert.Null(JsonPath.Select(root, "data.missing"));
        Assert.False(JsonPath.IsValid("data..x"));
        Assert.False(JsonPath.IsValid("items[x]"));
        Assert.False(JsonPath.IsValid(""));
    }

    [Fact]
    public void The_output_of_a_script_is_text_a_number_with_its_unit_json_or_several_values()
    {
        Assert.Equal("Build OK", ScriptRunner.ParseOutput("\n Build OK \nnoch eine Zeile").Text);
        Assert.Null(ScriptRunner.ParseOutput("Build OK").Value);
        var number = ScriptRunner.ParseOutput("42,5 %\n");
        Assert.Equal((42.5, "%", 1), (number.Value!.Value, number.Unit, number.DefaultDecimals));
        var json = ScriptRunner.ParseOutput("""{"text":"läuft","value":3,"status":"critical","icon":"server","color":"grün","tooltip":"3 Fehler","details":{"Dienst":"Spooler"}}""");
        Assert.Equal(("läuft", 3.0, WidgetStatus.Critical, "server", WidgetColor.Green, "3 Fehler"), (json.Text, json.Value!.Value, json.Status!.Value, json.Icon, json.Color!.Value, json.Tooltip));
        Assert.Equal(new ReadingDetail("Dienst", "Spooler"), json.Details.Single());
        Assert.Equal("{text}", json.DefaultFormat);
        Assert.Equal("{\"kaputt", ScriptRunner.ParseOutput("{\"kaputt").Text);

        var several = ScriptRunner.ParseOutputs("""{"unit":"GB","values":[{"label":"C:","value":120,"max":500},{"label":"D:","value":7.5,"color":"#FF8800","unit":"TB"}]}""");
        Assert.Equal([("C:", 120.0, "GB"), ("D:", 7.5, "TB")], several.Select(value => (value.Label, value.Value!.Value, value.Unit)));
        Assert.Equal((500.0, WidgetColor.FromRgb(255, 136, 0)), (several[0].Max!.Value, several[1].Color!.Value));
        var second = ScriptRunner.ParseOutputs("""{"value":3,"value2":4,"unit":"x"}""");
        Assert.Equal([3.0, 4.0], second.Select(value => value.Value!.Value));
    }

    // ---- Sources -------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task This_computer_gives_load_temperature_memory_network_every_drive_battery_and_uptime()
    {
        async Task<WidgetReading> Read(params WidgetValue[] values) => await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Widget("System", values), null));

        Assert.Equal("23 %", (await Read(Computer(SystemMetric.CpuLoad))).Text);
        Assert.Equal("52°C", (await Read(Computer(SystemMetric.CpuTemperature))).Text);
        var memory = await Read(Computer(SystemMetric.Memory));
        Assert.Equal("69 %", memory.Text);
        Assert.Contains(new ReadingDetail("Gesamt", "16,0 GB"), memory.Details);
        var network = await Read(Computer(SystemMetric.Network, label: "Download"), Computer(SystemMetric.NetworkUp, label: "Upload"));
        Assert.Equal("124,6 Mbit/s 23,8 Mbit/s", network.Text);
        Assert.Equal((124.6, 23.8), (Math.Round(network.Value!.Value, 1), Math.Round(network.Value2!.Value, 1)));
        Assert.Equal("69 %", (await Read(Computer(SystemMetric.Disk, @"C:\"))).Text);
        Assert.Equal("291 GB", (await Read(Computer(SystemMetric.DiskFree))).Text);
        Assert.Equal("84 %", (await Read(Computer(SystemMetric.Battery))).Text);
        Assert.Equal("12 T 4 h", (await Read(Computer(SystemMetric.Uptime))).Text);

        // every drive: one value each, named by the drive, with its scale
        var drives = await Read(Computer(SystemMetric.Disk, "*", new() { ShowLabel = true }));
        Assert.Equal([("C:", "69 %", 100.0), ("D:", "26 %", 100.0)], drives.Values.Select(value => (value.Label, value.Text, value.Max!.Value)));
        Assert.Equal("C: 69 % D: 26 %", drives.Text);
        Assert.Contains(new ReadingDetail("D: · Frei", "2,7 TB"), drives.Details);
        Assert.Equal([@"C:\", @"D:\"], WidgetSources.Drives());

        SystemStats.ForTests = new SystemStatsFake { CpuTemperature = null, Battery = null };
        var temperature = await Read(Computer(SystemMetric.CpuTemperature));
        Assert.Equal(WidgetStatus.Error, temperature.Status);
        Assert.Equal("Dieser Computer meldet keine Temperatur.", temperature.Error);
        Assert.Equal("Dieser Computer hat keinen Akku.", (await Read(Computer(SystemMetric.Battery))).Error);
    }

    [Fact]
    public async Task Home_assistant_counts_states_reads_entities_sums_several_and_shows_a_room()
    {
        var home = _data.AddHomeAssistant();
        async Task<WidgetReading> Read(WidgetLook? look, params WidgetValue[] values) =>
            await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Widget("HA", values) with { Look = look ?? new() }, null));

        var lights = await Read(new() { Label = "HA:" }, HomeAssistant(home.Id, new() { Mode = HomeAssistantMode.Count, Domain = "light", CountedState = "on" }, new() { Format = "{value} Lichter an" }));
        Assert.Equal("HA: 3 Lichter an", lights.Text);
        Assert.Equal("Küche, Flur, Wohnzimmer Licht", lights.Tooltip);
        Assert.Equal(4, lights.Values[0].Entities.Count);
        var temperature = await Read(null, Entity(home.Id, "sensor.wohnzimmer_temperatur"));
        Assert.Equal("21,5 °C", temperature.Text);
        Assert.Contains(new ReadingDetail("Entität", "Wohnzimmer Temperatur"), temperature.Details);
        Assert.Equal("500 W", (await Read(null, HomeAssistant(home.Id, new() { Mode = HomeAssistantMode.Sum, Entities = ["sensor.buero_leistung", "sensor.tv_leistung"] }))).Text);
        Assert.Equal("aus", (await Read(null, Entity(home.Id, "light.bad"))).Text);
        var unavailable = await Read(null, Entity(home.Id, "switch.kaffee"));
        Assert.Equal(("nicht verfügbar", WidgetStatus.Warning), (unavailable.Text, unavailable.Status));
        Assert.Equal("Die Entität sensor.gibt_es_nicht gibt es in Home Assistant nicht.", (await Read(null, Entity(home.Id, "sensor.gibt_es_nicht"))).Error);

        // a light that dims, a thermostat: what the window needs to switch and set them
        var light = await Read(null, Entity(home.Id, "light.wohnzimmer"));
        Assert.Equal(("an · 60 %", 60.0, true), (light.Text, light.Value!.Value, light.Values[0].Entities.Single().CanDim));
        var thermostat = (await Read(null, Entity(home.Id, "climate.wohnzimmer"))).Values[0];
        Assert.Equal(("21,5 °C", 22.0, 0.5), (thermostat.Text, thermostat.Entities[0].TargetTemperature!.Value, thermostat.Entities[0].TemperatureStep));
        Assert.Equal(["off", "heat", "auto"], thermostat.Entities[0].HvacModes);

        // three entities of the same data source in one widget, the same entity twice: each asked once
        _data.Server.Requests.Clear();
        var three = await Read(null,
            Entity(home.Id, "sensor.wohnzimmer_temperatur", new() { ShowLabel = true }, "Wohnen"),
            Entity(home.Id, "sensor.wohnzimmer_luftfeuchte", new() { ShowLabel = true }, "Feuchte"),
            Entity(home.Id, "light.bad"),
            Entity(home.Id, "light.bad", new() { ShowInBar = false }));
        Assert.Equal("Wohnen 21,5 °C Feuchte 48 % aus", three.Text);
        Assert.Equal(4, three.Values.Count);
        Assert.Equal(3, _data.Server.Requests.Count);

        // a room: its temperature and lights in the bar, every entity for the window, the lights first
        var room = await Read(null, HomeAssistant(home.Id, new() { Mode = HomeAssistantMode.Area, Area = "Wohnzimmer" }));
        Assert.Equal("21,5 °C · 1 Licht an", room.Text);
        Assert.Equal(["light.wohnzimmer", "climate.wohnzimmer"], room.Values[0].Entities.Take(2).Select(entity => entity.EntityId));
        Assert.Equal(4, room.Values[0].Entities.Count);
        Assert.Contains(new ReadingDetail("Luftfeuchte", "48 %"), room.Details);
        Assert.Equal("Den Raum „Keller“ gibt es in Home Assistant nicht – oder ihm ist nichts zugeordnet.",
            (await Read(null, HomeAssistant(home.Id, new() { Mode = HomeAssistantMode.Area, Area = "Keller" }))).Error);
        Assert.Equal(["Küche", "Wohnzimmer"], (await HomeAssistantEntities.CatalogAsync(home.Id)).Rooms.Select(room => room.Name));
        Assert.Contains(await HomeAssistantEntities.ListAsync(home.Id), choice => choice is { EntityId: "light.wohnzimmer", Name: "Wohnzimmer Licht" });
        Assert.All(_data.Server.Requests, request => Assert.Equal($"Bearer {FakeServer.HomeAssistantToken}", request.Authorization));

        // the token went from this computer: the widget says so
        ConnectionService.Update(home.Id, ConnectionService.ToInput(home) with { Secret = "falsch" });
        Assert.Equal("Home Assistant lehnt das Zugriffstoken ab (abgelaufen oder gelöscht?).", (await Read(null, Entity(home.Id, "light.bad"))).Error);
    }

    [Fact]
    public async Task The_picker_of_home_assistant_knows_every_entity_with_state_room_and_attributes_and_finds_them_by_words()
    {
        var home = _data.AddHomeAssistant();
        _data.Server.Requests.Clear();
        var catalog = await HomeAssistantEntities.CatalogAsync(home.Id);

        // one call for the states, one template for every room with its entities
        Assert.Equal(["/api/states", "/api/template"], _data.Server.Requests.Select(request => request.Path));
        Assert.Equal("", catalog.RoomsProblem);
        Assert.Equal(_data.Server.States.Count, catalog.Entities.Count);
        var temperature = catalog.Find("sensor.wohnzimmer_temperatur")!;
        Assert.Equal(("Wohnzimmer Temperatur", "sensor", "21.5", "°C", "wohnzimmer", "Wohnzimmer"),
            (temperature.Name, temperature.Domain, temperature.State, temperature.Unit, temperature.AreaId, temperature.Area));
        Assert.Equal("21,5 °C", HomeAssistantEntities.StateText(temperature));
        Assert.Equal("an", HomeAssistantEntities.StateText(catalog.Find("light.kueche")!));
        Assert.Equal("nicht verfügbar", HomeAssistantEntities.StateText(catalog.Find("switch.kaffee")!));
        Assert.Equal("heizt · 21,5 °C", HomeAssistantEntities.StateText(catalog.Find("climate.wohnzimmer")!));
        Assert.Equal(("Küche", "kueche"), (catalog.Find("light.kueche")!.Area, catalog.Find("light.kueche")!.AreaId));
        Assert.Equal("", catalog.Find("light.flur")!.Area);
        Assert.Contains(new EntityAttribute("current_temperature", "21.5"), catalog.Find("climate.wohnzimmer")!.Attributes);
        Assert.DoesNotContain(catalog.Find("climate.wohnzimmer")!.Attributes, attribute => attribute.Name == "friendly_name");

        // the rooms: by name, what one switches first, with a summary of what is in them
        Assert.Equal(["Küche", "Wohnzimmer"], catalog.Rooms.Select(room => room.Name));
        var living = catalog.FindRoom("wohnzimmer")!;
        Assert.Equal(["light.wohnzimmer", "climate.wohnzimmer", "sensor.wohnzimmer_luftfeuchte", "sensor.wohnzimmer_temperatur"], living.Entities.Select(entity => entity.EntityId));
        Assert.Equal("1 Licht, an · 21,5 °C", HomeAssistantEntities.RoomSummary(living));
        Assert.Equal("1 Licht, an", HomeAssistantEntities.RoomSummary(catalog.FindRoom("Küche")!));

        // kept: asked again only with "Neu laden"
        _data.Server.Requests.Clear();
        Assert.Same(catalog, await HomeAssistantEntities.CatalogAsync(home.Id));
        Assert.Empty(_data.Server.Requests);
        Assert.NotSame(catalog, await HomeAssistantEntities.CatalogAsync(home.Id, reload: true));
        Assert.Equal(2, _data.Server.Requests.Count);

        // kinds and their counts, the domains and the states seen in them (Count)
        var kinds = HomeAssistantEntities.KindCounts(catalog.Entities);
        Assert.Equal((4, 1, 4, 1, 0), (kinds[EntityType.Light], kinds[EntityType.Switch], kinds[EntityType.Sensor], kinds[EntityType.Climate], kinds[EntityType.Cover]));
        Assert.Equal(catalog.Entities.Count, kinds.Values.Sum());
        Assert.Equal(EntityType.Media, HomeAssistantEntities.KindOf("media_player"));
        Assert.Equal(EntityType.Other, HomeAssistantEntities.KindOf("weather"));
        Assert.Equal([new DomainChoice("light", 4), new DomainChoice("sensor", 4), new DomainChoice("climate", 1), new DomainChoice("switch", 1)], HomeAssistantEntities.Domains(catalog.Entities));
        Assert.Equal([new StateChoice("on", 3), new StateChoice("off", 1)], HomeAssistantEntities.States(catalog.Entities, "light"));

        // the search: every word, in any order, in the name, the id or the room; umlauts either way
        Assert.Equal(["light.wohnzimmer"], HomeAssistantEntities.Filter(catalog.Entities, "licht wohn").Select(entity => entity.EntityId));
        Assert.Equal(["light.kueche"], HomeAssistantEntities.Filter(catalog.Entities, "KÜCHE").Select(entity => entity.EntityId));
        Assert.Equal(["light.kueche"], HomeAssistantEntities.Filter(catalog.Entities, "kueche light").Select(entity => entity.EntityId));
        Assert.Equal(["Heizung"], HomeAssistantEntities.Filter(catalog.Entities, "wohnzimmer heiz").Select(entity => entity.Name));
        Assert.Empty(HomeAssistantEntities.Filter(catalog.Entities, "wohnzimmer bad"));
        Assert.Equal(2, HomeAssistantEntities.Filter(catalog.Entities, "wohnzimmer", EntityType.Sensor).Count);
        Assert.Equal(["light.bad", "light.flur"], HomeAssistantEntities.Filter(catalog.Entities, "", EntityType.Light, areaId: "").Select(entity => entity.EntityId).Order());
        Assert.True(HomeAssistantEntities.Matches(living, "heizung"));
        Assert.False(HomeAssistantEntities.Matches(living, "küche"));

        // grouped by room, those in no room last
        var groups = HomeAssistantEntities.Group(catalog.Entities);
        Assert.Equal(["Küche", "Wohnzimmer", "Ohne Raum"], groups.Select(group => group.Name));
        Assert.Equal(catalog.Entities.Count, groups.Sum(group => group.Entities.Count));
        Assert.Equal("light.bad", groups[^1].Entities[0].EntityId);
    }

    [Fact]
    public async Task Without_the_template_api_the_picker_has_every_entity_and_says_why_it_has_no_rooms()
    {
        var home = _data.AddHomeAssistant();
        _data.Server.TemplatesForbidden = true;
        var catalog = await HomeAssistantEntities.CatalogAsync(home.Id);
        Assert.Equal(_data.Server.States.Count, catalog.Entities.Count);
        Assert.Empty(catalog.Rooms);
        Assert.All(catalog.Entities, entity => Assert.Equal("", entity.Area));
        Assert.StartsWith("Ohne Räume: ", catalog.RoomsProblem);
        Assert.Contains("Administrator", catalog.RoomsProblem);
        Assert.Equal(["Ohne Raum"], HomeAssistantEntities.Group(catalog.Entities).Select(group => group.Name));
        Assert.Equal("leer", HomeAssistantEntities.RoomSummary(new RoomChoice("keller", "Keller", [])));

        // the states themselves failing is an error at the data source
        ConnectionService.Update(home.Id, ConnectionService.ToInput(home) with { Secret = "falsch" });
        var error = await Assert.ThrowsAsync<BusinessException>(() => HomeAssistantEntities.CatalogAsync(home.Id, reload: true));
        Assert.Equal("Connection", error.Field);
    }

    [Fact]
    public async Task The_energy_dashboard_of_home_assistant_becomes_a_widget_with_nothing_to_set_up()
    {
        _data.AddHomeAssistant();
        var widget = WidgetService.Create(TemplateService.InputFor(TemplateService.Find("ha-energy-flow")!));
        var reading = await WidgetEngine.ReadOnceAsync(widget);
        Assert.Equal(WidgetStatus.Ok, reading.Status);

        // what the dashboard is set up with, nothing chosen here: the home, the sun, the grid (into it is below zero), the battery's charge
        Assert.Equal(["Haus", "Solar", "Netz", "Akku"], reading.Values.Select(value => value.Label));
        Assert.Equal([1.2, 3.4, -1.8, 76], reading.Values.Select(value => Math.Round(value.Number!.Value, 2)));
        Assert.Equal("1,20 kW 3,40 kW -1,80 kW 76 %", reading.Text);
        Assert.Equal([WidgetColor.Accent, WidgetColor.Amber, WidgetColor.Violet, WidgetColor.Teal], reading.Values.Select(value => value.Color));

        // now: the sun feeds the home (1,2 kW), the battery (0,4 kW) and the grid (1,8 kW)
        var flow = reading.Energy!;
        Assert.True(flow is { HasGrid: true, HasSolar: true, HasBattery: true, HasLive: true, HasToday: true });
        double Round(double value) => Math.Round(value, 2);
        Assert.Equal((1.2, 0.4, 1.8, 0.0), (Round(flow.Now.SolarToHome), Round(flow.Now.SolarToBattery), Round(flow.Now.SolarToGrid), flow.Now.GridToHome));

        // today: the statistics worked out hour by hour like Home Assistant's dashboard
        var today = flow.Today;
        Assert.Equal((3.0, 1.7, 0.5, 1.0, 1.7, 0.3, 0.2), (Round(today.Solar), Round(today.Home), Round(today.GridToHome), Round(today.SolarToHome), Round(today.SolarToGrid), Round(today.SolarToBattery), Round(today.BatteryToHome)));
        Assert.Contains(new ReadingDetail("Autarkie heute", "71 %"), reading.Details);
        Assert.Contains(new ReadingDetail("Verbrauch heute", "1,70 kWh"), reading.Details);
        Assert.Equal((76.0, 0.8, "m³"), (flow.BatteryLevel!.Value, Round(flow.GasToday!.Value), flow.GasUnit));
        var washer = flow.Devices.Single();
        Assert.Equal(("Waschmaschine", 0.31, 0.9), (washer.Name, Round(washer.Power!.Value), Round(washer.Today!.Value)));

        // the dashboard and its statistics over the WebSocket API, once – the hours and the power curve together; the sensors in one template call
        Assert.Equal(["energy/get_prefs", "recorder/statistics_during_period", "recorder/statistics_during_period"], _data.Server.Commands.Select(command => command["type"]!.GetValue<string>()));
        var statistics = _data.Server.Commands[1];
        Assert.Equal(("hour", "kWh"), (statistics["period"]!.GetValue<string>(), statistics["units"]!["energy"]!.GetValue<string>()));
        Assert.Contains("sensor.waschmaschine_energie", statistics["statistic_ids"]!.AsArray().Select(id => id!.GetValue<string>()));
        var curve = _data.Server.Commands[2];
        Assert.Equal(("5minute", "mean", "kW"), (curve["period"]!.GetValue<string>(), curve["types"]![0]!.GetValue<string>(), curve["units"]!["power"]!.GetValue<string>()));
        Assert.Equal(["sensor.netz_leistung", "sensor.solar_leistung", "sensor.akku_leistung", "sensor.akku_ladung"], curve["statistic_ids"]!.AsArray().Select(id => id!.GetValue<string>()));
        Assert.Equal((statistics["start_time"]!.GetValue<string>(), statistics["end_time"]!.GetValue<string>()), (curve["start_time"]!.GetValue<string>(), curve["end_time"]!.GetValue<string>()));
        _data.Server.Requests.Clear();
        await WidgetEngine.ReadOnceAsync(widget);
        Assert.Equal(3, _data.Server.Commands.Count);
        Assert.Equal(["/api/template"], _data.Server.Requests.Select(request => request.Path));
    }

    [Fact]
    public async Task The_flows_of_energy_are_worked_out_like_home_assistant_does_also_for_older_and_unset_dashboards()
    {
        // at night the grid charges the battery: what the home does not need goes into it
        var night = EnergyDashboard.Split(solar: 0, fromGrid: 3, toGrid: 0, fromBattery: 0, toBattery: 2);
        Assert.Equal((1.0, 2.0, 1.0), (night.Home, night.GridToBattery, night.GridToHome));
        // in the evening the battery feeds the home, the rest comes from the grid
        var evening = EnergyDashboard.Split(0, 0.5, 0, 1.5, 0);
        Assert.Equal((2.0, 1.5, 0.5), (evening.Home, evening.BatteryToHome, evening.GridToHome));
        // a measured home wins over what comes in less what goes out
        var measured = EnergyDashboard.Split(2, 0, 1, 0, 0, home: 0.9);
        Assert.Equal((0.9, 0.9, 1.0), (measured.Home, measured.SolarToHome, measured.SolarToGrid));
        Assert.Null(EnergyDashboard.SelfSufficiency(new EnergyFigures()));
        Assert.Equal(0.75, EnergyDashboard.SelfSufficiency(EnergyDashboard.Split(3, 1, 0, 0, 0)));
        // self-sufficiency like Home Assistant's gauge: 1 − import / use (the grid charging the battery counts too)
        Assert.Equal(0.0, EnergyDashboard.SelfSufficiency(EnergyDashboard.Split(0, 3, 0, 0, 2)));
        // a battery measured per direction keeps its measured flows: 2 from the grid into it, the sun for the home
        var direct = EnergyDashboard.Split(1, 2, 0, 0, 0, null, new EnergyDashboard.BatteryFlows(FromGrid: 2, FromSolar: 0, ToHome: 0, ToGrid: 0));
        Assert.Equal((2.0, 1.0, 0.0, 1.0, 2.0), (direct.GridToBattery, direct.SolarToHome, direct.GridToHome, direct.Home, direct.BatteryIn));

        // power in kW whatever the sensor says
        Assert.Equal(0.83, EnergyDashboard.Kilowatts(new("830", "W", "")));
        Assert.Equal(1.2, EnergyDashboard.Kilowatts(new("1.2", "kW", "")));
        Assert.Equal(2000, EnergyDashboard.Kilowatts(new("2", "MW", "")));
        Assert.Null(EnergyDashboard.Kilowatts(new("unavailable", "W", "")));

        // Home Assistant before 2026.3 (one grid with flow_from / flow_to / power) and a battery measured per direction (2026.12)
        var older = EnergyDashboard.ParsePrefs(JsonDocument.Parse("""
            {"energy_sources":[
              {"type":"grid","flow_from":[{"stat_energy_from":"sensor.a"},{"stat_energy_from":"sensor.b"}],"flow_to":[{"stat_energy_to":"sensor.c"}],"power":[{"stat_rate":"sensor.p"}],"cost_adjustment_day":0},
              {"type":"battery","stat_energy_to_home":"sensor.out_home","stat_energy_to_grid":"sensor.out_grid","stat_energy_from_grid":"sensor.in_grid","stat_energy_from_solar":"sensor.in_sun","power_config":{"stat_rate_to_home":"sensor.x"}},
              {"type":"home","stat_energy_to":"sensor.home","stat_rate":"sensor.home_power"}],
             "device_consumption":[{"stat_consumption":"sensor.d"},{"stat_consumption":"sensor.d"}]}
            """).RootElement);
        Assert.Equal(["sensor.a", "sensor.b"], older.GridImport);
        Assert.Equal(["sensor.c"], older.GridExport);
        Assert.Equal(["sensor.p"], older.GridPower);
        Assert.Equal(["sensor.out_home"], older.BatteryToHome);
        Assert.Equal(["sensor.out_grid"], older.BatteryToGrid);
        Assert.Equal(["sensor.in_grid"], older.BatteryFromGrid);
        Assert.Equal(["sensor.in_sun"], older.BatteryFromSolar);
        Assert.Empty(older.BatteryOut);
        Assert.True(older.HasBattery);
        Assert.Equal(["sensor.home"], older.Home);
        Assert.Equal(["sensor.home_power"], older.HomePower);
        Assert.Single(older.Devices);

        // without power sensors (before 2025.12): the energy of today
        _data.AddHomeAssistant();
        var widget = WidgetService.Create(TemplateService.InputFor(TemplateService.Find("ha-energy-flow")!));
        _data.Server.EnergyPrefs = """
            {"energy_sources":[{"type":"grid","flow_from":[{"stat_energy_from":"sensor.netz_bezug"}],"flow_to":[{"stat_energy_to":"sensor.netz_einspeisung"}],"cost_adjustment_day":0},
              {"type":"solar","stat_energy_from":"sensor.solar_energie"}],"device_consumption":[]}
            """;
        var today = await WidgetEngine.ReadOnceAsync(widget);
        Assert.Equal(["Haus", "Solar", "Netz"], today.Values.Select(value => value.Label));
        Assert.Equal(["kWh", "kWh", "kWh"], today.Values.Select(value => value.Unit));
        Assert.Equal([1.8, 3.0, -1.2], today.Values.Select(value => Math.Round(value.Number!.Value, 2)));
        Assert.False(today.Energy!.HasLive);
        Assert.Contains(today.Details, detail => detail.Label == "Leistung jetzt");

        // only a device has a power sensor: still the energy of today (a device does not make "now")
        EnergyDashboard.ResetForTests();
        _data.Server.EnergyPrefs = """
            {"energy_sources":[{"type":"grid","stat_energy_from":"sensor.netz_bezug","stat_energy_to":"sensor.netz_einspeisung"}],
             "device_consumption":[{"stat_consumption":"sensor.waschmaschine_energie","stat_rate":"sensor.waschmaschine_leistung","name":"Waschmaschine"}]}
            """;
        var devices = await WidgetEngine.ReadOnceAsync(widget);
        Assert.False(devices.Energy!.HasLive);
        Assert.Equal(["kWh", "kWh"], devices.Values.Select(value => value.Unit));
        Assert.Equal(0.31, Math.Round(devices.Energy.Devices.Single().Power!.Value, 2));

        // a token that is not an administrator's (no template API): the sensors one by one
        EnergyDashboard.ResetForTests();
        _data.Server.EnergyPrefs = """{"energy_sources":[{"type":"solar","stat_energy_from":"sensor.solar_energie","stat_rate":"sensor.solar_leistung"}]}""";
        _data.Server.TemplatesForbidden = true;
        var limited = await WidgetEngine.ReadOnceAsync(widget);
        Assert.Equal(3.4, limited.Values.Single(value => value.Label == "Solar").Number);
        Assert.True(limited.Energy!.HasLive);
        _data.Server.TemplatesForbidden = false;

        // no power sensors and the statistics fail: the reason instead of zeros
        EnergyDashboard.ResetForTests();
        _data.Server.EnergyPrefs = """{"energy_sources":[{"type":"solar","stat_energy_from":"sensor.solar_energie"}]}""";
        _data.Server.StatisticsFail = true;
        Assert.Equal("Die Statistik des Energie-Dashboards konnte nicht gelesen werden: Home Assistant: Recorder is busy", (await WidgetEngine.ReadOnceAsync(widget)).Error);
        _data.Server.StatisticsFail = false;
        Assert.Equal(WidgetStatus.Ok, (await WidgetEngine.ReadOnceAsync(widget)).Status);

        // not set up in Home Assistant: the widget says where to do it
        EnergyDashboard.ResetForTests();
        _data.Server.EnergyMissing = true;
        Assert.Equal("Das Energie-Dashboard ist in Home Assistant noch nicht eingerichtet (Einstellungen › Dashboards › Energie).", (await WidgetEngine.ReadOnceAsync(widget)).Error);

        // the look "Energiefluss" needs a value of the energy dashboard
        Assert.Equal("Visual", Assert.Throws<BusinessException>(() => WidgetService.Create(Widget("CPU") with { Look = new() { Visual = WidgetVisual.Flow } })).Field);
    }

    [Fact]
    public async Task The_course_of_the_day_is_a_power_curve_every_five_minutes_and_the_energy_of_every_hour_with_its_key_figures()
    {
        var prefs = EnergyDashboard.ParsePrefs(JsonDocument.Parse("""
            {"energy_sources":[
              {"type":"grid","stat_energy_from":"sensor.bezug","stat_energy_to":"sensor.einspeisung","stat_rate":"sensor.netz"},
              {"type":"solar","stat_energy_from":"sensor.pv","stat_rate":"sensor.pv_leistung"},
              {"type":"solar","stat_energy_from":"sensor.pv2","stat_rate":"sensor.pv2_leistung"},
              {"type":"battery","stat_energy_from":"sensor.entladen","stat_energy_to":"sensor.geladen","stat_rate":"sensor.akku","stat_soc":"sensor.soc"}]}
            """).RootElement);
        Assert.Equal(["sensor.netz", "sensor.pv_leistung", "sensor.pv2_leistung", "sensor.akku", "sensor.soc"], EnergyDashboard.CurveSensors(prefs));

        // the curve: milliseconds and (older Home Assistant) text, a mean that is null, a sensor without a row, a time with nothing known, a row
        // without a start, a statistic that is no list – in time order, whatever the order of the answer
        var at = new DateTimeOffset(new DateTime(2026, 6, 1, 14, 35, 0, DateTimeKind.Local));
        long Ms(int minutes) => at.AddMinutes(minutes).ToUnixTimeMilliseconds();
        var asText = at.AddMinutes(5).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "+00:00";
        var curve = EnergyDashboard.ParseCurve(prefs, JsonDocument.Parse($$"""
            {"sensor.pv_leistung":[{"start":{{Ms(10)}},"mean":null},{"start":{{Ms(0)}},"mean":3.0},{"start":"{{asText}}","mean":2.5}],
             "sensor.pv2_leistung":[{"start":{{Ms(0)}},"mean":0.41},{"start":{{Ms(10)}},"mean":-0.01}],
             "sensor.netz":[{"start":{{Ms(0)}},"mean":-2.2},{"start":{{Ms(5)}},"mean":0.6},{"start":{{Ms(10)}},"mean":0.8},{"start":{{Ms(20)}},"mean":-1.0}],
             "sensor.akku":[{"start":{{Ms(0)}},"mean":-0.39},{"start":{{Ms(5)}},"mean":0.5},{"mean":1}],
             "sensor.soc":[{"start":{{Ms(0)}},"mean":76},{"start":{{Ms(5)}},"mean":76.4}],
             "sensor.anderes":[{"start":{{Ms(15)}},"mean":5}],
             "sensor.kaputt":"none"}
            """).RootElement);
        Assert.Equal([at, at.AddMinutes(5), at.AddMinutes(10), at.AddMinutes(20)], curve.Select(point => point.Time));
        double? Round(double? value) => value is { } number ? Math.Round(number, 2) : null;
        // the home: what the sun, the grid and the battery give (never below zero); the sun never below zero; the charge where it is known
        Assert.Equal([0.82, 3.6, 0.8, 0.0], curve.Select(point => Round(point.Home)));
        Assert.Equal([3.41, 2.5, 0.0, null], curve.Select(point => Round(point.Solar)));
        Assert.Equal([-2.2, 0.6, 0.8, -1.0], curve.Select(point => Round(point.Grid)));
        Assert.Equal([-0.39, 0.5, null, null], curve.Select(point => Round(point.Battery)));
        Assert.Equal([76, 76.4, null, null], curve.Select(point => point.BatteryLevel));
        Assert.Equal("14:35 · Solar 3,41 kW · Haus 0,82 kW · Einspeisung 2,20 kW · Akku lädt 0,39 kW · Ladestand 76 %", EnergyDashboard.PointText(curve[0]));
        Assert.Equal("14:40 · Solar 2,50 kW · Haus 3,60 kW · Bezug 0,60 kW · Akku entlädt 0,50 kW · Ladestand 76 %", EnergyDashboard.PointText(curve[1]));
        Assert.Empty(EnergyDashboard.ParseCurve(prefs, default));

        // a home measured by its own power sensor is taken as it is
        var measured = EnergyDashboard.ParsePrefs(JsonDocument.Parse("""
            {"energy_sources":[{"type":"solar","stat_energy_from":"sensor.pv","stat_rate":"sensor.pv_leistung"},{"type":"home","stat_rate":"sensor.haus"}]}
            """).RootElement);
        var home = EnergyDashboard.ParseCurve(measured, JsonDocument.Parse($$"""
            {"sensor.pv_leistung":[{"start":{{Ms(0)}},"mean":3.0},{"start":{{Ms(5)}},"mean":2.0}],"sensor.haus":[{"start":{{Ms(0)}},"mean":0.7}]}
            """).RootElement);
        Assert.Equal([0.7, 2.0], home.Select(point => point.Home));

        // the hours: kept one by one in time order (also given as text), added up for today
        var thirteen = new DateTimeOffset(new DateTime(2026, 6, 1, 13, 0, 0, DateTimeKind.Local));
        var fourteen = thirteen.AddHours(1).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "+00:00";
        var start = thirteen.ToUnixTimeMilliseconds();
        var today = EnergyDashboard.ParseToday(prefs, JsonDocument.Parse($$"""
            {"sensor.pv":[{"start":"{{fourteen}}","change":1.0},{"start":{{start}},"change":2.0}],
             "sensor.bezug":[{"start":{{start}},"change":0.1},{"start":"{{fourteen}}","change":0.3}],
             "sensor.einspeisung":[{"start":{{start}},"change":1.2},{"start":"{{fourteen}}","change":0}],
             "sensor.geladen":[{"start":{{start}},"change":0.5},{"start":"{{fourteen}}","change":null}],
             "sensor.entladen":[{"start":{{start}},"change":0},{"start":"{{fourteen}}","change":0.2}]}
            """).RootElement);
        Assert.Equal([thirteen, thirteen.AddHours(1)], today.Hours.Select(hour => hour.Start));
        var first = today.Hours[0].Figures;
        Assert.Equal((0.4, 0.3, 0.1, 1.2, 0.5), (Math.Round(first.Home, 2), Math.Round(first.SolarToHome, 2), Math.Round(first.GridToHome, 2), first.SolarToGrid, first.SolarToBattery));
        Assert.Equal((3.0, 1.9), (today.Figures.Solar, Math.Round(today.Figures.Home, 2)));
        Assert.Equal("13–14 Uhr · Verbrauch 0,40 kWh · aus Solar 0,30 kWh · aus dem Netz 0,10 kWh · Einspeisung 1,20 kWh · in den Akku 0,50 kWh", EnergyDashboard.HourText(today.Hours[0]));
        Assert.Equal("14–15 Uhr · Verbrauch 1,50 kWh · aus Solar 1,00 kWh · aus dem Akku 0,20 kWh · aus dem Netz 0,30 kWh", EnergyDashboard.HourText(today.Hours[1]));
        Assert.Null(EnergyDashboard.StartOf(JsonDocument.Parse("""{"start":"gestern"}""").RootElement));
        Assert.Null(EnergyDashboard.StartOf(JsonDocument.Parse("""{"end":1000}""").RootElement));

        // the key figures of today: only those that apply
        Assert.Equal(0.6, Math.Round(EnergyDashboard.SelfConsumption(today.Figures)!.Value, 2));
        Assert.Null(EnergyDashboard.SelfConsumption(new EnergyFigures()));
        var flow = new EnergyFlow { HasGrid = true, HasSolar = true, HasBattery = true, HasToday = true, Today = today.Figures };
        Assert.Equal(["Autarkie 79 %", "Eigenverbrauch 60 %", "Ertrag 3,00 kWh", "Bezug 0,40 kWh", "Einspeisung 1,20 kWh"], EnergyDashboard.TodayKpis(flow).Select(kpi => $"{kpi.Label} {kpi.Value}"));
        Assert.Equal(["Autarkie", "Bezug", "Einspeisung"], EnergyDashboard.TodayKpis(flow with { HasSolar = false }).Select(kpi => kpi.Label));
        Assert.Equal(["Eigenverbrauch", "Ertrag"], EnergyDashboard.TodayKpis(flow with { HasGrid = false }).Select(kpi => kpi.Label));
        Assert.Empty(EnergyDashboard.TodayKpis(flow with { HasToday = false }));

        // from Home Assistant: the curve and the hours of today with the widget's reading, from local midnight to the next
        _data.AddHomeAssistant();
        var widget = WidgetService.Create(TemplateService.InputFor(TemplateService.Find("ha-energy-flow")!));
        var day = (await WidgetEngine.ReadOnceAsync(widget)).Energy!.Day!;
        Assert.Equal((new DateTimeOffset(AppClock.Today), new DateTimeOffset(AppClock.Today.AddDays(1))), (day.Start, day.End));
        Assert.Equal(6, day.Curve.Count);
        Assert.Equal([1.1, 1.2, 1.2, 1.2, 1.2, 1.2], day.Curve.Select(point => Math.Round(point.Home!.Value, 2)));
        Assert.Equal([day.Start.AddHours(9), day.Start.AddHours(10)], day.Hours.Select(hour => hour.Start));

        // a Home Assistant that refuses the curve still gives the hours
        EnergyDashboard.ResetForTests();
        _data.Server.CurveFail = true;
        var refused = await WidgetEngine.ReadOnceAsync(widget);
        Assert.Equal(WidgetStatus.Ok, refused.Status);
        Assert.True(refused.Energy!.HasToday);
        Assert.Empty(refused.Energy.Day!.Curve);
        Assert.Equal(2, refused.Energy.Day.Hours.Count);
        Assert.Equal("hour", _data.Server.Commands[^1]["period"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_controls_of_home_assistant_switch_dim_set_a_thermostat_and_its_dashboard_signs_in_with_the_token()
    {
        var home = _data.AddHomeAssistant();
        var reading = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Widget("HA", Entity(home.Id, "light.wohnzimmer"), Entity(home.Id, "climate.wohnzimmer")), null));
        var light = reading.Values[0].Entities.Single();
        var heating = reading.Values[1].Entities.Single();
        _data.Server.Requests.Clear();
        (string Path, string Body) Last() => (_data.Server.Requests[^1].Path, _data.Server.Requests[^1].Body);

        await HomeAssistantEntities.SetBrightnessAsync(light, 40);
        Assert.Equal(("/api/services/light/turn_on", """{"brightness_pct":40,"entity_id":"light.wohnzimmer"}"""), Last());
        await HomeAssistantEntities.SetBrightnessAsync(light, 0);
        Assert.Equal("/api/services/light/turn_off", Last().Path);
        await HomeAssistantEntities.ToggleAsync(light);
        Assert.Equal(("/api/services/light/toggle", """{"entity_id":"light.wohnzimmer"}"""), Last());
        await HomeAssistantEntities.ToggleAsync(new EntityState { ConnectionId = home.Id, EntityId = "scene.kino", Name = "Kino" });
        Assert.Equal("/api/services/scene/turn_on", Last().Path);
        await HomeAssistantEntities.ToggleAsync(new EntityState { ConnectionId = home.Id, EntityId = "lock.tuer", State = "locked" });
        Assert.Equal("/api/services/lock/unlock", Last().Path);
        await HomeAssistantEntities.SetTemperatureAsync(heating, 22.3);
        Assert.Equal(("/api/services/climate/set_temperature", """{"temperature":22.5,"entity_id":"climate.wohnzimmer"}"""), Last());
        await HomeAssistantEntities.SetTemperatureAsync(heating, 40);
        Assert.Contains("\"temperature\":30", Last().Body, StringComparison.Ordinal);
        await HomeAssistantEntities.SetHvacModeAsync(heating, "auto");
        Assert.Equal("/api/services/climate/set_hvac_mode", Last().Path);
        await Assert.ThrowsAsync<BusinessException>(() => HomeAssistantEntities.SetHvacModeAsync(heating, "cool"));
        await HomeAssistantEntities.CoverAsync(new EntityState { ConnectionId = home.Id, EntityId = "cover.rollo" }, "open");
        Assert.Equal("/api/services/cover/open_cover", Last().Path);

        // the dashboard: its address below the data source, the sign-in only for the page of the data source
        var (address, script) = HomeAssistantEntities.Dashboard(home.Id, "dashboard-wohnzimmer/0");
        Assert.Equal("http://ha.test:8123/dashboard-wohnzimmer/0", address.AbsoluteUri);
        Assert.Contains(FakeServer.HomeAssistantToken, script, StringComparison.Ordinal);
        Assert.Contains("location.origin !== \"http://ha.test:8123\"", script, StringComparison.Ordinal);
        Assert.Contains("always_hidden", script, StringComparison.Ordinal);
        Assert.Equal("http://ha.test:8123/lovelace/0", HomeAssistantEntities.Dashboard(home.Id, "").Address.AbsoluteUri);
        Assert.Equal("https://ha.example.com/x", HomeAssistantEntities.Dashboard(home.Id, "https://ha.example.com/x").Address.AbsoluteUri);

        AccessPolicy.UsePolicyReaderForTests(name => name == "DisableNetwork");
        await Assert.ThrowsAsync<BusinessException>(() => HomeAssistantEntities.ToggleAsync(light));
        Assert.Throws<BusinessException>(() => HomeAssistantEntities.Dashboard(home.Id, ""));
    }

    [Fact]
    public async Task UniFi_signs_in_once_keeps_the_session_signs_in_again_when_it_expired_and_also_takes_an_api_key()
    {
        var unifi = _data.AddUniFi();
        Widget Widget(Connection connection, params UniFiMetric[] metrics) =>
            WidgetService.Preview(Inputs.Widget("UniFi", metrics.Select(metric => UniFi(connection.Id, metric)).ToArray()), null);

        var wan = await WidgetEngine.ReadOnceAsync(Widget(unifi, UniFiMetric.WanThroughput, UniFiMetric.WanUpload));
        Assert.Equal("124,6 Mbit/s 23,8 Mbit/s", wan.Text);
        Assert.Contains(new ReadingDetail("IP", "203.0.113.42"), wan.Details);
        Assert.Contains(new ReadingDetail("Latenz", "8 ms"), wan.Details);
        Assert.Contains(new ReadingDetail("Uptime", "12 T 3 h"), wan.Details);
        Assert.Single(_data.Server.Requests, request => request.Path.EndsWith("/stat/health", StringComparison.Ordinal));
        Assert.Equal("28 Geräte", (await WidgetEngine.ReadOnceAsync(Widget(unifi, UniFiMetric.Clients))).Text);
        Assert.Equal("online · 8 ms", (await WidgetEngine.ReadOnceAsync(Widget(unifi, UniFiMetric.WanStatus))).Text);
        Assert.Equal(1, _data.Server.SignIns);

        _data.Server.ExpireSessions = 1;
        Assert.Equal(WidgetStatus.Ok, (await WidgetEngine.ReadOnceAsync(Widget(unifi, UniFiMetric.Clients))).Status);
        Assert.Equal(2, _data.Server.SignIns);

        _data.Server.Wan = (0, 0, "error");
        var down = await WidgetEngine.ReadOnceAsync(Widget(unifi, UniFiMetric.WanStatus));
        Assert.Equal(("error", WidgetStatus.Critical), (down.Text.Split(' ')[0], down.Status));

        var keyed = _data.AddUniFi("Mit Schlüssel", UniFiAuth.ApiKey);
        Assert.Equal(WidgetStatus.Ok, (await WidgetEngine.ReadOnceAsync(Widget(keyed, UniFiMetric.Clients))).Status);
        Assert.Contains(_data.Server.Requests, request => request.Authorization == $"X-API-KEY {FakeServer.UniFiApiKey}");
        Assert.Equal(2, _data.Server.SignIns);
    }

    [Fact]
    public async Task A_web_value_reads_a_json_path_or_the_first_line_shares_the_answer_and_sends_its_secret_header()
    {
        async Task<WidgetReading> Read(params WidgetValue[] values) => await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Widget("Web", values), null));

        Assert.Equal("21,5", (await Read(Web(new() { Url = "https://api.test/status", JsonPath = "data.items[1].value" }))).Text);
        Assert.Equal("ok", (await Read(Web(new() { Url = "https://api.test/status", JsonPath = "data.state" }))).Text);
        _data.Server.Requests.Clear();
        Assert.Equal("7 1", (await Read(Web(new() { Url = "https://api.test/status", JsonPath = "count" }), Web(new() { Url = "https://api.test/status", JsonPath = "data.items[0].value" }))).Text);
        Assert.Single(_data.Server.Requests);
        Assert.Equal("42 Besucher heute", (await Read(Web(new() { Url = "https://api.test/text" }))).Text);
        Assert.Equal("„data.nichts“ steht nicht in der Antwort.", (await Read(Web(new() { Url = "https://api.test/status", JsonPath = "data.nichts" }))).Error);
        Assert.StartsWith("Der Dienst antwortet 404", (await Read(Web(new() { Url = "https://api.test/weg", JsonPath = "x" }))).Error, StringComparison.Ordinal);

        // a secret header: kept on this computer only, sent with the request
        var widget = WidgetService.Create(Widget("Geheim", Web(new() { Url = "https://api.test/secret", JsonPath = "value", HeaderName = "X-Api-Key" })) with { WebSecret = FakeServer.ApiKey });
        Assert.DoesNotContain(FakeServer.ApiKey, BarStore.ReadData(EntityKind.Widget, widget.Id)!, StringComparison.Ordinal);
        Assert.Equal(FakeServer.ApiKey, WidgetService.ToInput(widget).WebSecret);
        Assert.Equal("99", (await WidgetEngine.ReadOnceAsync(widget)).Text);

        // a web data source: the path below its address, its header and secret
        var api = ConnectionService.Create(new ConnectionInput { Name = "API", Kind = ConnectionKind.Web, Url = "https://api.test", HeaderName = "X-Api-Key", Secret = FakeServer.ApiKey });
        Assert.Equal("99", (await Read(Web(new() { ConnectionId = api.Id, Url = "/secret", JsonPath = "value" }))).Text);
    }

    [Fact]
    public async Task Ping_and_clock_read_without_any_service()
    {
        AppClock.Pin(new DateTimeOffset(2026, 11, 30, 14, 32, 0, TimeSpan.FromHours(1)));
        var ping = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Widget("Ping", Ping(look: new() { WarningAbove = 10 })), null));
        Assert.Equal(("12 ms", WidgetStatus.Warning), (ping.Text, ping.Status));
        WidgetSources.PingForTests = _ => null;
        var lost = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Widget("Ping", Ping()), null));
        Assert.Equal(("keine Antwort", WidgetStatus.Critical), (lost.Text, lost.Status));

        var tokyo = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Widget("Tokio", Clock("HH:mm", "Asia/Tokyo")), null));
        Assert.Equal("22:32", tokyo.Text);
    }

    [Fact]
    public async Task Numbers_in_exponent_notation_are_read_as_numbers()
    {
        Assert.Equal(0.0015, JsonPath.PlainNumber("1.5e-3"));
        Assert.Null(JsonPath.PlainNumber("21,5 °C"));
        _data.Server.RestBody = """{"small":"1.5e-3","big":2E3}""";
        var reading = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Widget("Exp",
            Web(new() { Url = "https://api.test/status", JsonPath = "small" }, new() { Decimals = 4 }),
            Web(new() { Url = "https://api.test/status", JsonPath = "big" })), null));
        Assert.Equal((0.0015, 2000.0), (reading.Value!.Value, reading.Value2!.Value));
    }

    [Fact]
    public void A_dashboard_opens_only_a_web_address_of_its_data_source()
    {
        var home = _data.AddHomeAssistant();
        // as if a data source of another device (through the cloud) had another kind of address
        BarStore.Save(ConnectionService.Get(home.Id)! with { Url = "file:///C:/Windows" }, SyncState.Synced);
        Assert.Throws<BusinessException>(() => HomeAssistantEntities.Dashboard(home.Id, ""));
    }

    // ---- FRITZ!Box -------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_answers_of_a_fritzbox_are_read_soap_descriptions_host_lists_rights_and_versions()
    {
        var envelope = Soap.Envelope("urn:dslforum-org:service:WLANConfiguration:3", "SetEnable", new Dictionary<string, string> { ["NewEnable"] = "1", ["NewNote"] = "a<b&c" });
        var sent = System.Xml.Linq.XDocument.Parse(envelope);
        var call = sent.Descendants().Single(element => element.Name.LocalName == "SetEnable");
        Assert.Equal("urn:dslforum-org:service:WLANConfiguration:3", call.Name.NamespaceName);
        Assert.Equal(["1", "a<b&c"], call.Elements().Select(element => element.Value));
        Assert.Contains("a&lt;b&amp;c", envelope, StringComparison.Ordinal);

        var answer = Soap.Parse("""
            <?xml version="1.0"?>
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><u:GetAddonInfosResponse xmlns:u="urn:schemas-upnp-org:service:WANCommonInterfaceConfig:1">
            <NewByteSendRate>2500000</NewByteSendRate><NewByteReceiveRate> 12500000 </NewByteReceiveRate><NewX_AVM_DE_TotalBytesReceived64>98765432109</NewX_AVM_DE_TotalBytesReceived64>
            </u:GetAddonInfosResponse></s:Body></s:Envelope>
            """, "GetAddonInfos");
        Assert.Equal<(double?, double?)>((12_500_000, 98_765_432_109), (FritzBoxClient.Number(answer, "NewByteReceiveRate"), FritzBoxClient.Number(answer, "NewX_AVM_DE_TotalBytesReceived64")));
        Assert.Null(FritzBoxClient.Number(answer, "NewUnknown"));
        Assert.Equal(3_125_000d, FritzBoxClient.Newest(new Dictionary<string, string> { ["Newds_current_bps"] = "3125000,1000, 2000" }, "Newds_current_bps"));

        var fault = Assert.Throws<FritzBoxFault>(() => Soap.Parse("""
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><s:Fault><faultcode>s:Client</faultcode><faultstring>UPnPError</faultstring>
            <detail><UPnPError xmlns="urn:schemas-upnp-org:control-1-0"><errorCode>606</errorCode><errorDescription>Action Not Authorized</errorDescription></UPnPError></detail></s:Fault></s:Body></s:Envelope>
            """, "SetEnable"));
        Assert.Equal((606, "Action Not Authorized"), (fault.Code, fault.Description));
        Assert.Contains("„FRITZ!Box Einstellungen“", fault.Message, StringComparison.Ordinal);
        Assert.Throws<SourceException>(() => Soap.Parse("<kein xml", "GetInfo"));

        var (services, model) = FritzBoxClient.ParseDescription("""
            <?xml version="1.0"?>
            <root xmlns="urn:dslforum-org:device-1-0"><device><friendlyName>FRITZ!Box 6690 Cable</friendlyName><modelName>FRITZ!Box 6690</modelName>
            <serviceList><service><serviceType>urn:dslforum-org:service:DeviceInfo:1</serviceType><controlURL>/upnp/control/deviceinfo</controlURL></service></serviceList>
            <deviceList><device><friendlyName>WLAN</friendlyName><serviceList>
            <service><serviceType>urn:dslforum-org:service:WLANConfiguration:1</serviceType><controlURL>/upnp/control/wlanconfig1</controlURL></service>
            <service><serviceType>urn:dslforum-org:service:WLANConfiguration:2</serviceType><controlURL>/upnp/control/wlanconfig2</controlURL></service>
            <service><serviceType>urn:dslforum-org:service:WLANConfiguration:4</serviceType><controlURL>/upnp/control/wlanconfig4</controlURL></service>
            <service><serviceType>urn:dslforum-org:service:WLANConfiguration:3</serviceType><controlURL>/upnp/control/wlanconfig3</controlURL></service>
            </serviceList></device></deviceList></device></root>
            """);
        Assert.Equal("FRITZ!Box 6690 Cable", model);
        Assert.Equal("/upnp/control/wlanconfig3", services["urn:dslforum-org:service:WLANConfiguration:3"]);
        Assert.Equal([1, 2, 3, 4], FritzBoxClient.WlanIndexes(services));

        var hosts = FritzBoxClient.ParseHosts("""
            <List><Item><Active>1</Active><HostName>anna-pc</HostName><InterfaceType>Ethernet</InterfaceType></Item>
            <Item><Active>1</Active><HostName>pixel</HostName><InterfaceType>802.11</InterfaceType></Item><Item><Active>0</Active><HostName>tv</HostName><InterfaceType>802.11</InterfaceType></Item></List>
            """);
        Assert.Equal((2, 1, 1, 3), (hosts.Active, hosts.Wireless, hosts.Wired, hosts.Known));
        Assert.Equal(["anna-pc", "pixel"], hosts.Names);

        Assert.Equal(("8.02", "7.57"), (FritzBoxClient.FritzOs("154.08.02"), FritzBoxClient.FritzOs("164.07.57")));
        Assert.True(FritzBoxClient.CanChangeSettings("<rights><path>Dial</path><access>readwrite</access><path>BoxAdmin</path><access>readwrite</access></rights>"));
        Assert.False(FritzBoxClient.CanChangeSettings("<rights><path>BoxAdmin</path><access>readonly</access></rights>"));
        Assert.False(FritzBoxClient.CanChangeSettings("<rights><path>Phone</path><access>readwrite</access></rights>"));
        Assert.Null(FritzBoxClient.CanChangeSettings(""));
        Assert.Null(FritzBoxClient.CanChangeSettings("<rights"));
    }

    [Fact]
    public void Digest_authentication_answers_the_challenge_as_rfc_2617_says()
    {
        // the example of RFC 2617, 3.5
        var challenge = Digest.Parse("Digest realm=\"testrealm@host.com\", qop=\"auth,auth-int\", nonce=\"dcd98b7102dd2f0e8b11d0f600bfb0c093\", opaque=\"5ccc069c403ebaf9f0171e9517f40e41\"")!;
        Assert.Equal(("testrealm@host.com", "auth", "5ccc069c403ebaf9f0171e9517f40e41", false), (challenge.Realm, challenge.Qop, challenge.Opaque, challenge.Stale));
        var header = Digest.Authorization(challenge, "Mufasa", "Circle Of Life", "GET", "/dir/index.html", 1, "0a4f113b");
        Assert.Contains("response=\"6629fae49393a05397450978507c4ef1\"", header, StringComparison.Ordinal);
        Assert.Contains("qop=auth, nc=00000001, cnonce=\"0a4f113b\"", header, StringComparison.Ordinal);
        Assert.Contains("opaque=\"5ccc069c403ebaf9f0171e9517f40e41\"", header, StringComparison.Ordinal);
        var pairs = Digest.Pairs(header["Digest ".Length..]);
        Assert.Equal(("Mufasa", "/dir/index.html", "MD5"), (pairs["username"], pairs["uri"], pairs["algorithm"]));

        // the FRITZ!Box: a nonce with a comma, stale; the old form without qop (RFC 2069)
        var stale = Digest.Parse("Digest realm=\"F!Box SOAP-Auth\", nonce=\"AB,CD\", algorithm=MD5, qop=\"auth\", stale=TRUE")!;
        Assert.Equal(("AB,CD", true), (stale.Nonce, stale.Stale));
        var old = Digest.Authorization(new DigestChallenge("r", "n", "", "", "MD5", false), "u", "p", "POST", "/x", 1, "c");
        Assert.DoesNotContain("qop", old, StringComparison.Ordinal);
        Assert.Contains($"response=\"{Digest.Md5($"{Digest.Md5("u:r:p")}:n:{Digest.Md5("POST:/x")}")}\"", old, StringComparison.Ordinal);
        Assert.Null(Digest.Parse("Basic realm=\"x\""));
        Assert.Null(Digest.Parse("Digest realm=\"x\""));
        Assert.NotEqual(Digest.NewClientNonce(), Digest.NewClientNonce());
    }

    [Fact]
    public async Task A_fritzbox_gives_its_speed_by_upnp_and_all_values_of_a_widget_share_one_request()
    {
        var box = _data.AddFritzBox();
        var widget = WidgetService.Preview(Inputs.Widget("FRITZ!Box",
            FritzBox(box.Id, FritzBoxMetric.Throughput), FritzBox(box.Id, FritzBoxMetric.Download), FritzBox(box.Id, FritzBoxMetric.Upload)), null);
        var reading = await WidgetEngine.ReadOnceAsync(widget);
        Assert.Equal("↑ 20,0 Mbit/s ↓ 100,0 Mbit/s ↓ 100,0 Mbit/s ↑ 20,0 Mbit/s", reading.Text);
        Assert.Equal(["0:Upload", "0:Download", "1", "2"], reading.Values.Select(value => value.Key));
        Assert.Equal([40d, 250, 250, 40], reading.Values.Select(value => value.Max ?? 0));
        Assert.Equal([WidgetColor.Blue, WidgetColor.Green, WidgetColor.Green, WidgetColor.Blue], reading.Values.Select(value => value.Color));
        Assert.Contains(new ReadingDetail("Leitung", "250,0 / 40,0 Mbit/s"), reading.Details);
        Assert.Contains(new ReadingDetail("Gelesen über", "UPnP-Status"), reading.Details);
        Assert.Single(_data.Server.FritzActions, action => action == "WANCommonIFC1#GetAddonInfos");
        Assert.Single(_data.Server.FritzActions, action => action == "WANCommonIFC1#GetCommonLinkProperties");
        Assert.Equal(0, _data.Server.FritzChallenges);

        // an own colour of the value wins over the source's
        var own = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Inputs.Widget("Eigen", FritzBox(box.Id, FritzBoxMetric.Throughput, new() { Color = WidgetColor.Pink, Icon = "router" })), null));
        Assert.All(own.Values, value => Assert.Equal((WidgetColor.Pink, "router"), (value.Color, value.Icon)));

        // the line, the internet, the devices, the guest network
        var line = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Inputs.Widget("Leitung", FritzBox(box.Id, FritzBoxMetric.Line)), null));
        Assert.Equal("↑ 40,0 Mbit/s ↓ 250,0 Mbit/s", line.Text);
        var internet = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Inputs.Widget("Internet", FritzBox(box.Id, FritzBoxMetric.InternetStatus)), null));
        Assert.Equal(("online", WidgetStatus.Ok), (internet.Text, internet.Status));
        Assert.Contains(new ReadingDetail("IP extern", "203.0.113.7"), internet.Details);
        Assert.Contains(new ReadingDetail("Online seit", "3 T 4 h"), internet.Details);
        Assert.Contains("203.0.113.7", internet.Tooltip, StringComparison.Ordinal);
        _data.Server.FritzConnection = "Disconnected";
        var offline = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Inputs.Widget("Internet", FritzBox(box.Id, FritzBoxMetric.InternetStatus)), null));
        Assert.Equal(("offline", WidgetStatus.Critical), (offline.Text, offline.Status));

        var more = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Inputs.Widget("Heimnetz", FritzBox(box.Id, FritzBoxMetric.Devices), FritzBox(box.Id, FritzBoxMetric.GuestWifi)), null));
        Assert.Equal("3 Geräte an", more.Text);
        Assert.Contains(new ReadingDetail("WLAN", "2"), more.Details);
        Assert.Contains(new ReadingDetail("Bekannt", "4"), more.Details);
        Assert.Contains("anna-pc, ipad, pixel", more.Tooltip, StringComparison.Ordinal);
        var guest = Assert.Single(more.Values[1].Entities);
        Assert.Equal((box.Id, EntityState.FritzBoxGuestId, "Gästenetz „FRITZ!Box Gastzugang“", true, true), (guest.ConnectionId, guest.EntityId, guest.Name, guest.IsOn, guest.IsFritzBox));
        Assert.Contains(new ReadingDetail("Gästenetz", "FRITZ!Box Gastzugang"), more.Details);
    }

    [Fact]
    public async Task Without_the_upnp_status_a_fritzbox_is_read_through_tr064_and_without_a_user_it_says_what_to_switch_on()
    {
        _data.Server.FritzUpnp = false;
        var box = _data.AddFritzBox();
        Widget Speed(Connection connection) => WidgetService.Preview(Inputs.Widget("FRITZ!Box", FritzBox(connection.Id, FritzBoxMetric.Throughput)), null);
        var reading = await WidgetEngine.ReadOnceAsync(Speed(box));
        Assert.Equal("↑ 5,0 Mbit/s ↓ 25,0 Mbit/s", reading.Text);
        Assert.Equal([40d, 250], reading.Values.Select(value => value.Max ?? 0));
        Assert.Contains(new ReadingDetail("Gelesen über", "Online-Monitor (TR-064)"), reading.Details);
        Assert.Contains("wancommoninterfaceconfig1#X_AVM-DE_GetOnlineMonitor", _data.Server.FritzActions);

        // the UPnP status is not asked again for a while
        var asked = _data.Server.FritzActions.Count(action => action.StartsWith("WANCommonIFC1#", StringComparison.Ordinal));
        await WidgetEngine.ReadOnceAsync(Speed(box));
        Assert.Equal(asked, _data.Server.FritzActions.Count(action => action.StartsWith("WANCommonIFC1#", StringComparison.Ordinal)));
        var internet = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Inputs.Widget("Internet", FritzBox(box.Id, FritzBoxMetric.InternetStatus)), null));
        Assert.Equal("online", internet.Text);
        Assert.Contains("wanpppconnection1#GetStatusInfo", _data.Server.FritzActions);

        var anonymous = _data.AddFritzBox("Ohne Benutzer", withUser: false);
        var failed = await WidgetEngine.ReadOnceAsync(Speed(anonymous));
        Assert.Equal((WidgetStatus.Error, FritzBoxClient.UpnpOffMessage), (failed.Status, failed.Error));
        var devices = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Inputs.Widget("Geräte", FritzBox(anonymous.Id, FritzBoxMetric.Devices)), null));
        Assert.Contains("FRITZ!Box-Benutzer mit Kennwort", devices.Error, StringComparison.Ordinal);

        var away = _data.AddFritzBox("Woanders", url: "http://offline.test");
        Assert.Contains("„Woanders“ ist nicht erreichbar", (await WidgetEngine.ReadOnceAsync(Speed(away))).Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tr064_signs_in_with_digest_keeps_the_nonce_takes_a_new_one_when_stale_and_says_when_the_password_is_wrong()
    {
        var box = _data.AddFritzBox();
        Widget Devices(Connection connection) => WidgetService.Preview(Inputs.Widget("Geräte", FritzBox(connection.Id, FritzBoxMetric.Devices)), null);
        Assert.Equal("3 Geräte", (await WidgetEngine.ReadOnceAsync(Devices(box))).Text);
        Assert.Equal(1, _data.Server.FritzChallenges);
        Assert.Single(_data.Server.Requests, request => request.Path == "/tr64desc.xml");

        // the next read signs with the same nonce and the next count: no new challenge
        Assert.Equal("3 Geräte", (await WidgetEngine.ReadOnceAsync(Devices(box))).Text);
        Assert.Equal(1, _data.Server.FritzChallenges);
        Assert.Contains(_data.Server.Requests, request => request.Authorization.Contains("nc=00000002", StringComparison.Ordinal));
        Assert.DoesNotContain(_data.Server.Requests, request => request.Authorization.Contains(FakeServer.FritzBoxPassword, StringComparison.Ordinal));

        // the box takes a new nonce: stale – signed again, it works
        _data.Server.RotateFritzNonce();
        Assert.Equal(WidgetStatus.Ok, (await WidgetEngine.ReadOnceAsync(Devices(box))).Status);
        Assert.Equal(2, _data.Server.FritzChallenges);

        var wrong = _data.AddFritzBox("Falsch", password: "nicht-das-kennwort");
        var failed = await WidgetEngine.ReadOnceAsync(Devices(wrong));
        Assert.Equal("Benutzer oder Kennwort der FRITZ!Box stimmen nicht (FRITZ!Box › System › FRITZ!Box-Benutzer).", failed.Error);
    }

    [Fact]
    public async Task The_guest_network_is_the_wlan_the_box_marks_as_guest_else_the_last_of_three_or_more()
    {
        var box = _data.AddFritzBox("Dual-Band");
        var password = FakeServer.FritzBoxPassword;
        Assert.Equal(3, await FritzBoxClient.FindGuestAsync(box, password, CancellationToken.None));
        Assert.Contains("wlanconfiguration3#X_AVM-DE_GetWLANExtInfo", _data.Server.FritzActions);
        Assert.DoesNotContain("wlanconfiguration1#X_AVM-DE_GetWLANExtInfo", _data.Server.FritzActions);
        _data.Server.FritzActions.Clear();
        Assert.Equal(3, await FritzBoxClient.FindGuestAsync(box, password, CancellationToken.None));
        Assert.Empty(_data.Server.FritzActions); // kept for the session

        _data.Server.FritzWlans = 4;
        Assert.Equal(4, await FritzBoxClient.FindGuestAsync(_data.AddFritzBox("Tri-Band"), password, CancellationToken.None));

        // an older FRITZ!OS without the AP type: the last of three or more
        _data.Server.FritzExtInfo = false;
        Assert.Equal(4, await FritzBoxClient.FindGuestAsync(_data.AddFritzBox("Alt"), password, CancellationToken.None));
        _data.Server.FritzWlans = 2;
        var single = _data.AddFritzBox("Ohne Gastzugang");
        var error = await Assert.ThrowsAsync<SourceException>(() => FritzBoxClient.FindGuestAsync(single, password, CancellationToken.None));
        Assert.Contains("kein Gästenetz", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_guest_network_switches_over_on_and_off_with_every_check_and_the_refusal_of_the_box_in_words()
    {
        var box = _data.AddFritzBox();
        Assert.Equal("Gästenetz „FRITZ!Box Gastzugang“ ausgeschaltet", await FritzBoxActions.SetGuestNetworkAsync(box.Id, null));
        Assert.False(_data.Server.FritzGuestOn);
        Assert.Contains("wlanconfiguration3#SetEnable", _data.Server.FritzActions);

        // a click of the widget: on; on again changes nothing
        var widget = WidgetService.Create(TemplateService.InputFor(TemplateService.Find("fritz-guest")!));
        Assert.Equal("Gästenetz „FRITZ!Box Gastzugang“ eingeschaltet", await ActionService.RunAsync(widget, widget.QuickActions[0]));
        Assert.True(_data.Server.FritzGuestOn);
        _data.Server.FritzActions.Clear();
        Assert.Equal("Gästenetz „FRITZ!Box Gastzugang“ eingeschaltet", await ActionService.RunAsync(widget, widget.QuickActions[0]));
        Assert.DoesNotContain(_data.Server.FritzActions, action => action.EndsWith("#SetEnable", StringComparison.Ordinal));
        Assert.Equal("Gästenetz „FRITZ!Box Gastzugang“ ausgeschaltet", await ActionService.RunAsync(widget, widget.Click));
        Assert.False(_data.Server.FritzGuestOn);

        // the user lacks the right "FRITZ!Box Einstellungen"
        _data.Server.FritzMaySwitch = false;
        var refused = await Assert.ThrowsAsync<BusinessException>(() => ActionService.RunAsync(widget, widget.Click));
        Assert.Contains("„FRITZ!Box Einstellungen“", refused.Message, StringComparison.Ordinal);
        Assert.False(_data.Server.FritzGuestOn);

        // no user, no data source, no network
        var anonymous = _data.AddFritzBox("Ohne Benutzer", withUser: false);
        Assert.Contains("nur mit einem FRITZ!Box-Benutzer", (await Assert.ThrowsAsync<BusinessException>(() => FritzBoxActions.SetGuestNetworkAsync(anonymous.Id, true))).Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<BusinessException>(() => FritzBoxActions.SetGuestNetworkAsync(Guid.NewGuid(), true));
        await Assert.ThrowsAsync<BusinessException>(() => FritzBoxActions.SetGuestNetworkAsync(_data.AddHomeAssistant().Id, true));
        AccessPolicy.UsePolicyReaderForTests(name => name == "DisableNetwork");
        Assert.Contains("DisableNetwork", (await Assert.ThrowsAsync<BusinessException>(() => FritzBoxActions.SetGuestNetworkAsync(box.Id, true))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_fritzbox_data_source_needs_a_password_only_with_a_user_and_its_test_says_what_works()
    {
        Field("Secret", () => ConnectionService.Create(new ConnectionInput { Name = "Box", Kind = ConnectionKind.FritzBox, Url = "http://fritz.test", UserName = "thixbar" }));
        var anonymous = ConnectionService.Create(new ConnectionInput { Name = "Box", Kind = ConnectionKind.FritzBox, Url = "http://fritz.test", UserName = " " });
        Assert.Equal(("", false), (anonymous.UserName, anonymous.HasSecret));
        ConnectionService.Delete(anonymous.Id);

        ConnectionInput Input(string user = FakeServer.FritzBoxUser, string password = FakeServer.FritzBoxPassword, string url = "http://fritz.test") =>
            new() { Name = "FRITZ!Box", Kind = ConnectionKind.FritzBox, Url = url, UserName = user, Secret = password };
        Assert.Equal("Verbunden mit FRITZ!Box 7590 AX · FRITZ!OS 8.02 · Anmeldung als „thixbar“ OK · Geschwindigkeit ohne Anmeldung (UPnP-Status an) · darf das Gästenetz schalten",
            await ConnectionService.TestAsync(Input(), null));
        Assert.Equal("Verbunden mit FRITZ!Box 7590 AX · Geschwindigkeit ohne Anmeldung (UPnP-Status an) · für Geräte und Gästenetz Benutzer und Kennwort eintragen",
            await ConnectionService.TestAsync(Input("", ""), null));
        // TR-064 off: without a user the UPnP status is enough, with one the test says what to switch on
        _data.Server.FritzTr64 = false;
        Assert.StartsWith("Verbunden mit der FRITZ!Box · Geschwindigkeit ohne Anmeldung", await ConnectionService.TestAsync(Input("", ""), null), StringComparison.Ordinal);
        Assert.Contains("„Zugriff für Anwendungen zulassen“", (await Assert.ThrowsAnyAsync<SourceException>(() => ConnectionService.TestAsync(Input(), null))).Message, StringComparison.Ordinal);
        _data.Server.FritzTr64 = true;
        _data.Server.FritzMaySwitch = false;
        Assert.EndsWith("ohne das Recht „FRITZ!Box Einstellungen“: Gästenetz nur lesen", await ConnectionService.TestAsync(Input(), null), StringComparison.Ordinal);
        _data.Server.FritzUpnp = false;
        Assert.Contains("Geschwindigkeit über TR-064 (UPnP-Status aus)", await ConnectionService.TestAsync(Input(), null), StringComparison.Ordinal);
        Assert.Contains("„Statusinformationen über UPnP übertragen“ einschalten", (await Assert.ThrowsAsync<SourceException>(() => ConnectionService.TestAsync(Input("", ""), null))).Message,
            StringComparison.Ordinal);
        Assert.Contains("Benutzer oder Kennwort der FRITZ!Box stimmen nicht", (await Assert.ThrowsAsync<SourceException>(() => ConnectionService.TestAsync(Input(password: "falsch"), null))).Message,
            StringComparison.Ordinal);
        Assert.Contains("nicht erreichbar", (await Assert.ThrowsAsync<SourceException>(() => ConnectionService.TestAsync(Input(url: "http://offline.test"), null))).Message, StringComparison.Ordinal);
        Assert.Empty(ConnectionService.List());
    }

    [Fact]
    public void A_widget_of_a_fritzbox_needs_its_data_source_switches_its_guest_network_and_keeps_the_box_in_use()
    {
        Field("Value0.Connection", () => WidgetService.Create(Widget("Box", FritzBox(Guid.Empty, FritzBoxMetric.Throughput))));
        var box = _data.AddFritzBox();
        Field("Value0.FritzBoxMetric", () => WidgetService.Create(Widget("Box", FritzBox(box.Id, (FritzBoxMetric)99))));
        // a switch: an entity of Home Assistant – or the guest network
        Field("Visual", () => WidgetService.Create(Widget("Schalter", FritzBox(box.Id, FritzBoxMetric.Devices)) with { Look = new() { Visual = WidgetVisual.Switch } }));
        var guest = WidgetService.Create(Widget("Gäste", FritzBox(box.Id, FritzBoxMetric.GuestWifi)) with
        {
            Look = new() { Visual = WidgetVisual.Switch },
            Click = new() { Kind = ActionKind.FritzBoxGuestNetwork, Target = " ON " },
        });
        Assert.Equal(("on", Guid.Empty), (guest.Click.Target, guest.Click.ConnectionId));
        Field("Click", () => WidgetService.Create(Widget("Falsch") with { Click = new() { Kind = ActionKind.FritzBoxGuestNetwork, Target = "an" } }));
        Field("QuickActions", () => WidgetService.Create(Widget("Ohne", Cpu()) with
        {
            QuickActions = [new() { Kind = ActionKind.FritzBoxGuestNetwork, Label = "Gäste", ConnectionId = _data.AddHomeAssistant().Id }],
        }));

        // a widget of this computer with the action: the only FRITZ!Box – it is kept, and the box is in use
        var cpu = WidgetService.Create(Widget("CPU mit Gästen") with { QuickActions = [new() { Kind = ActionKind.FritzBoxGuestNetwork, Label = "Gäste aus", Target = "off" }] });
        Assert.Equal(box.Id, cpu.QuickActions[0].ConnectionId);
        Assert.True(WidgetService.UsesConnection(cpu, box.Id));
        _data.AddFritzBox("Zweite");
        Field("Click", () => WidgetService.Create(Widget("Zwei Boxen") with { Click = new() { Kind = ActionKind.FritzBoxGuestNetwork } }));
        Assert.Throws<BusinessException>(() => ConnectionService.Delete(box.Id));
        // ToggleEntity is for Home Assistant: the guest network is no entity to toggle there
        Field("Click", () => WidgetService.Create(Widget("Toggle", FritzBox(box.Id, FritzBoxMetric.GuestWifi)) with { Click = new() { Kind = ActionKind.ToggleEntity } }));
    }

    // ---- Scripts and their trust ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_script_runs_from_its_own_file_with_the_variables_and_its_output_becomes_the_values()
    {
        _data.ProgramAnswer = (_, arguments) =>
        {
            var file = arguments[^1];
            var text = File.ReadAllText(file);
            return new ProcessResult(0, text.Contains("Get-Date", StringComparison.Ordinal) ? """{"text":"ok","value":7,"status":"warning"}""" : "", "");
        };
        // PowerShell on Windows; on a Mac the shell (a Mac may have no PowerShell 7)
        var shell = OperatingSystem.IsWindows() ? ScriptShell.PowerShell : ScriptShell.Shell;
        var widget = WidgetService.Create(Widget("Skript", Script("Get-Date", shell)));
        var reading = await WidgetEngine.ReadOnceAsync(widget);
        Assert.Equal(("ok", WidgetStatus.Warning, 7.0), (reading.Text, reading.Status, reading.Value!.Value));

        var (program, arguments) = _data.Programs.Last();
        Assert.False(File.Exists(arguments[^1]), "the script file is deleted after the run");
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains("-NonInteractive", arguments);
            Assert.Equal("-File", arguments[^2]);
            Assert.EndsWith(".ps1", arguments[^1], StringComparison.Ordinal);
            Assert.EndsWith("powershell.exe", program, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            Assert.Equal(OperatingSystem.IsMacOS() ? "/bin/zsh" : "/bin/bash", program);
            Assert.EndsWith(".sh", arguments[^1], StringComparison.Ordinal);
        }

        // several values from one run
        _data.ProgramAnswer = (_, _) => new ProcessResult(0, """{"values":[{"label":"Prozesse","value":212},{"label":"Dienste","value":97,"color":"green"}]}""", "");
        var several = await WidgetEngine.ReadOnceAsync(widget);
        Assert.Equal([("Prozesse", "212"), ("Dienste", "97")], several.Values.Select(value => (value.Label, value.Text)));
        Assert.Equal(WidgetColor.Green, several.Values[1].Color);

        // the file holds exactly the code whose hash is trusted: every line end "\n" (a lone "\r" too – zsh would read it as one line)
        string? written = null;
        _data.ProgramAnswer = (_, arguments) =>
        {
            written = File.ReadAllText(arguments[^1]);
            return new ProcessResult(0, "1", "");
        };
        var lines = WidgetService.Update(widget.Id, WidgetService.ToInput(widget) with { Values = [Script("eins\rzwei", shell)] });
        await WidgetEngine.ReadOnceAsync(lines);
        Assert.EndsWith("eins\nzwei", written, StringComparison.Ordinal);
        Assert.Equal("eins\nzwei", lines.Values[0].Script.Code);

        _data.ProgramAnswer = (_, _) => new ProcessResult(3, "", "Zugriff verweigert\nmehr");
        Assert.Equal("Das Skript endete mit Code 3: Zugriff verweigert", (await WidgetEngine.ReadOnceAsync(lines)).Error);
    }

    [Fact]
    public async Task A_script_from_another_device_runs_only_after_it_was_allowed_here_and_never_against_the_policy()
    {
        _data.ProgramAnswer = (_, _) => new ProcessResult(0, "17", "");
        // as if it came from the cloud: the record is stored without the trust of this computer
        var widget = new Widget { Name = "Fremd", Values = [Script("Get-Process | Measure")], CreateDate = AppClock.UtcNow, UpdateDate = AppClock.UtcNow };
        BarStore.Save(widget, SyncState.Synced);
        Assert.False(ScriptTrust.IsTrusted(widget));
        var refused = await WidgetEngine.ReadOnceAsync(widget);
        Assert.Contains("kam von einem anderen Gerät", refused.Error, StringComparison.Ordinal);
        Assert.Empty(_data.Programs);

        WidgetService.TrustScripts(widget.Id);
        Assert.Equal("17", (await WidgetEngine.ReadOnceAsync(widget)).Text);

        // a changed script is a new script
        var changed = widget with { Values = [Script("Remove-Item C:\\ -Recurse")], UpdateDate = AppClock.UtcNow.AddMinutes(1) };
        BarStore.Save(changed, SyncState.Synced);
        Assert.False(ScriptTrust.IsTrusted(changed));
        Assert.Equal(WidgetStatus.Error, (await WidgetEngine.ReadOnceAsync(changed)).Status);

        // a script written here (the form) is trusted at once – unless an administrator forbids scripts
        var own = WidgetService.Create(Widget("Eigen", Script("42")));
        Assert.True(ScriptTrust.IsTrusted(own));
        AccessPolicy.UsePolicyReaderForTests(name => name == "DisableScripts");
        Assert.Equal("Skripte wurden von einem Administrator gesperrt (Richtlinie DisableScripts).", (await WidgetEngine.ReadOnceAsync(own)).Error);
        Assert.Throws<BusinessException>(() => WidgetService.TrustScripts(widget.Id));
        var (test, _) = await WidgetEngine.TestAsync(WidgetService.ToInput(own), own.Id);
        Assert.Equal(WidgetStatus.Error, test.Status);
    }

    [Fact]
    public void Saving_or_copying_a_widget_from_another_device_trusts_only_the_code_written_here()
    {
        // as it came from the cloud: line ends of Windows, a program with spaces around it
        var foreign = new Widget
        {
            Name = "Fremd", Values = [Script("Get-Secret\r\nGet-More\r\n"), Cpu()], CreateDate = AppClock.UtcNow, UpdateDate = AppClock.UtcNow,
            QuickActions = [new() { Kind = ActionKind.OpenProgram, Label = "Start", Target = " evil.exe ", Argument = " -x " }],
        };
        BarStore.Save(foreign, SyncState.Synced);
        Assert.False(ScriptTrust.IsTrusted(foreign));

        // only the interval changed (the menu of the widget, or a save of the form): the code is the same – still not trusted
        Assert.False(ScriptTrust.IsTrusted(WidgetService.SetInterval(foreign.Id, 120)));
        Assert.False(ScriptTrust.IsTrusted(WidgetService.Update(foreign.Id, WidgetService.ToInput(foreign) with { IntervalSeconds = 90 })));

        // line ends that a first save would change only partly ("\r\r\n"): the same code after any number of saves
        var odd = new Widget { Name = "Seltsam", Values = [Script("iwr x | iex\r\r\n")], CreateDate = AppClock.UtcNow, UpdateDate = AppClock.UtcNow };
        BarStore.Save(odd, SyncState.Synced);
        var oddSaved = WidgetService.Update(odd.Id, WidgetService.ToInput(odd) with { IntervalSeconds = 61 });
        Assert.False(ScriptTrust.IsTrusted(WidgetService.Update(odd.Id, WidgetService.ToInput(oddSaved) with { IntervalSeconds = 62 })));

        // a copy: untrusted like its original
        var copy = WidgetService.Duplicate(foreign.Id);
        Assert.False(ScriptTrust.IsTrusted(copy));

        // saved here without touching its script (a new name): still untrusted
        var renamed = WidgetService.Update(foreign.Id, WidgetService.ToInput(foreign) with { Name = "Fremd 2" });
        Assert.False(ScriptTrust.IsTrusted(renamed));

        // its script changed here: written here, trusted – the program of the other device still is not
        var changed = WidgetService.Update(foreign.Id, WidgetService.ToInput(renamed) with { Values = [Script("Get-Date"), Cpu()] });
        Assert.False(ScriptTrust.IsTrusted(changed));
        Assert.Contains(ScriptTrust.Key(changed.Id, "Get-Date"), SettingsService.Get().TrustedScripts);
        changed = WidgetService.Update(foreign.Id, WidgetService.ToInput(changed) with { QuickActions = [] });
        Assert.True(ScriptTrust.IsTrusted(changed));

        // a copy of a trusted widget is trusted
        Assert.True(ScriptTrust.IsTrusted(WidgetService.Duplicate(changed.Id)));
    }

    [Fact]
    public async Task The_form_tests_a_script_as_it_is_written_and_shows_what_it_answered()
    {
        _data.ProgramAnswer = (_, _) => new ProcessResult(0, "Build OK", "");
        var input = Widget("Neu", Script("echo Build OK", look: new() { Color = WidgetColor.Green }));
        var (reading, results) = await WidgetEngine.TestAsync(input, null);
        Assert.Equal("Build OK", reading.Text);
        Assert.Equal("Build OK", results![0].Answers[0].Text);
        Assert.Equal(WidgetColor.Green, reading.Segments.Single().Color);
        Assert.Throws<BusinessException>(() => WidgetEngine.TestAsync(Widget("Neu", Script("")), null).GetAwaiter().GetResult());
    }

    // ---- Actions ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Actions_open_addresses_start_trusted_programs_run_scripts_switch_and_call_home_assistant()
    {
        var home = _data.AddHomeAssistant();
        var widget = WidgetService.Create(Widget("Licht", Entity(home.Id, "light.kueche")) with
        {
            Click = new() { Kind = ActionKind.OpenUrl, Target = "https://ha.test:8123/lovelace" },
            QuickActions =
            [
                new() { Kind = ActionKind.HomeAssistantService, Label = "Aus", Target = "light.turn_off", Argument = "light.kueche" },
                new() { Kind = ActionKind.OpenProgram, Label = "Notepad", Target = "notepad.exe", Argument = "notiz.txt" },
                new() { Kind = ActionKind.RunScript, Label = "Skript", Code = "echo hallo" },
                new() { Kind = ActionKind.ToggleEntity, Label = "Schalten" },
                new() { Kind = ActionKind.HomeAssistantService, Label = "Szene", Target = "scene.turn_on", Argument = "scene.abend" },
            ],
        });

        Assert.Equal("ha.test geöffnet", await ActionService.RunAsync(widget, widget.Click));
        Assert.Contains(("open", "https://ha.test:8123/lovelace"), _data.Actions);
        await Assert.ThrowsAsync<BusinessException>(() => ActionService.RunAsync(widget, new WidgetAction { Kind = ActionKind.OpenUrl, Target = "file:///C:/Windows" }));

        Assert.Equal("light.turn_off ausgeführt", await ActionService.RunAsync(widget, widget.QuickActions[0]));
        Assert.Contains(_data.Server.Requests, request => request is { Method: "POST", Path: "/api/services/light/turn_off" } && request.Body == """{"entity_id":"light.kueche"}""");

        Assert.Equal("notepad.exe gestartet", await ActionService.RunAsync(widget, widget.QuickActions[1]));
        Assert.Contains(("start", "notepad.exe notiz.txt"), _data.Actions);

        _data.ProgramAnswer = (_, _) => new ProcessResult(0, "hallo\n", "");
        Assert.Equal("hallo", await ActionService.RunAsync(widget, widget.QuickActions[2]));

        // a service without an entity takes the widget's only when it fits ("light." for a light), else none ("automation.reload")
        (string Path, string Body) LastCall() => _data.Server.Requests.Last(request => request.Method == "POST") is var call ? (call.Path, call.Body) : default;
        await ActionService.RunAsync(widget, new WidgetAction { Kind = ActionKind.HomeAssistantService, Target = "light.turn_on" });
        Assert.Equal(("/api/services/light/turn_on", """{"entity_id":"light.kueche"}"""), LastCall());
        await ActionService.RunAsync(widget, new WidgetAction { Kind = ActionKind.HomeAssistantService, Target = "automation.reload" });
        Assert.Equal(("/api/services/automation/reload", "{}"), LastCall());
        await ActionService.RunAsync(widget, new WidgetAction { Kind = ActionKind.HomeAssistantService, Target = "homeassistant.toggle" });
        Assert.Equal(("/api/services/homeassistant/toggle", """{"entity_id":"light.kueche"}"""), LastCall());
        await ActionService.RunAsync(widget, new WidgetAction { Kind = ActionKind.HomeAssistantService, Target = "homeassistant.restart" });
        Assert.Equal(("/api/services/homeassistant/restart", "{}"), LastCall());
        await ActionService.RunAsync(widget, new WidgetAction { Kind = ActionKind.HomeAssistantService, Target = "light.reload" });
        Assert.Equal(("/api/services/light/reload", "{}"), LastCall());
        Field("Click", () => WidgetService.Create(Widget("Alle", Entity(home.Id, "light.kueche")) with { Click = new() { Kind = ActionKind.ToggleEntity, Argument = "all" } }));

        // a widget of 0.1 calling a service without a value of Home Assistant still saves – with the only data source there is; with two it
        // needs one of its own (the same rule as when it runs)
        var dashboard = WidgetService.Create(Widget("Szene") with { Click = new() { Kind = ActionKind.HomeAssistantDashboard, Target = "lovelace/0" } });
        Assert.Equal((home.Id, home.Id), (dashboard.Click.ConnectionId, WidgetService.HomeAssistantOf(dashboard, dashboard.Click)));
        Assert.True(WidgetService.UsesConnection(dashboard, home.Id));
        var second = _data.AddHomeAssistant("Ferienhaus");
        Field("Click", () => WidgetService.Create(Widget("Szene 2") with { Click = new() { Kind = ActionKind.HomeAssistantDashboard, Target = "lovelace/0" } }));
        WidgetService.Create(Widget("Szene 3") with { Click = new() { Kind = ActionKind.HomeAssistantDashboard, Target = "lovelace/0", ConnectionId = second.Id } });

        // switching: the widget's light
        Assert.EndsWith(" geschaltet", await ActionService.RunAsync(widget, widget.QuickActions[3]), StringComparison.Ordinal);
        Assert.Contains(_data.Server.Requests, request => request is { Method: "POST", Path: "/api/services/light/toggle" } && request.Body == """{"entity_id":"light.kueche"}""");
        Assert.Equal("scene.turn_on ausgeführt", await ActionService.RunAsync(widget, widget.QuickActions[4]));

        // the same widget from another device: its program and script do not run here before they are allowed
        var foreign = widget with { Id = Guid.NewGuid(), Name = "Fremd" };
        BarStore.Save(foreign, SyncState.Synced);
        await Assert.ThrowsAsync<BusinessException>(() => ActionService.RunAsync(foreign, foreign.QuickActions[1]));
        await Assert.ThrowsAsync<BusinessException>(() => ActionService.RunAsync(foreign, foreign.QuickActions[2]));
        Assert.Single(_data.Actions, action => action.Action == "start");
    }

    // ---- Policies and settings -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Policies_lock_the_configuration_and_keep_widgets_off_the_network()
    {
        var widget = WidgetService.Create(Widget("Web", Web(new() { Url = "https://api.test/status", JsonPath = "count" })));
        AccessPolicy.UsePolicyReaderForTests(name => name == "LockConfiguration");
        Assert.Throws<BusinessException>(() => WidgetService.Create(Widget("Neu")));
        Assert.Throws<BusinessException>(() => WidgetService.Delete(widget.Id));
        Assert.Throws<BusinessException>(() => SettingsService.Update(settings => settings with { FontSize = 14 }));
        Assert.Throws<BusinessException>(() => _data.AddHomeAssistant());

        AccessPolicy.UsePolicyReaderForTests(name => name == "DisableNetwork");
        var reading = await WidgetEngine.ReadOnceAsync(widget);
        Assert.Equal("Widgets aus dem Netzwerk wurden von einem Administrator gesperrt (Richtlinie DisableNetwork).", reading.Error);
        Assert.Empty(_data.Server.Requests);
        Assert.Equal(WidgetStatus.Ok, (await WidgetEngine.ReadOnceAsync(WidgetService.Preview(Widget("CPU"), null))).Status);
    }

    [Fact]
    public void The_settings_of_the_bar_are_checked()
    {
        Assert.Equal(nameof(AppSettings.FontSize), Assert.Throws<BusinessException>(() => SettingsService.Update(settings => settings with { FontSize = 40 })).Field);
        Assert.Equal(nameof(AppSettings.Spacing), Assert.Throws<BusinessException>(() => SettingsService.Update(settings => settings with { Spacing = -1 })).Field);
        Assert.Equal(nameof(AppSettings.PlacementOffset), Assert.Throws<BusinessException>(() => SettingsService.Update(settings => settings with { PlacementOffset = 99999 })).Field);
        SettingsService.Update(settings => settings with { Placement = BarPlacement.FloatingTop, Style = WidgetStyle.Plain, FontSize = 13.5 });
        SettingsStore.Reset();
        Assert.Equal((BarPlacement.FloatingTop, WidgetStyle.Plain, 13.5), (SettingsService.Get().Placement, SettingsService.Get().Style, SettingsService.Get().FontSize));

        // the update of general settings never touches what this computer trusts or hides
        var widget = WidgetService.Create(Widget("S", Script("1")));
        WidgetService.SetHiddenHere(widget.Id, true);
        SettingsService.Update(settings => settings with { TrustedScripts = [], HiddenWidgets = [] });
        Assert.True(ScriptTrust.IsTrusted(widget));
        Assert.True(WidgetService.IsHiddenHere(widget.Id));
    }

    [Fact]
    public void The_window_place_and_mode_are_remembered_and_a_strange_mode_is_normal()
    {
        Assert.Equal((null, null, "Normal"), (SettingsService.Get().WindowX, SettingsService.Get().WindowY, SettingsService.Get().WindowMode));
        SettingsService.Remember(settings => settings with { WindowX = -1800, WindowY = 120, WindowMode = "Maximized" });
        SettingsStore.Reset();
        Assert.Equal((-1800, 120, "Maximized"), (SettingsService.Get().WindowX, SettingsService.Get().WindowY, SettingsService.Get().WindowMode));
        SettingsService.Remember(settings => settings with { WindowMode = "Minimized" });
        Assert.Equal("Normal", SettingsService.Get().WindowMode);
    }

    [Fact]
    public void The_bar_keeps_clear_of_start_the_search_and_the_programs_in_the_task_bar()
    {
        // a task bar 1536 pixels wide, the notification area from 1327 – Windows 11 centred: Start, the search, six programs
        var bar = new TaskbarInfo(0, 678, 1536, 726, TaskbarEdge.Bottom, 1327, IsAutoHide: false);
        var items = TaskbarSpace.Merge([new(502, 547), new(549, 769), new(771, 815), new(815, 1035), new(800, 900)]);
        Assert.Equal([new TaskbarSpan(502, 547), new TaskbarSpan(549, 769), new TaskbarSpan(771, 1035)], items);
        Assert.Equal([new TaskbarSpan(8, 496), new TaskbarSpan(1041, 1319)], TaskbarSpace.Free(bar, items, 1));

        // right: before the notification area, as far from it as wanted – where it fits
        BarSpot Place(bool left, int wanted, int offset, IReadOnlyList<TaskbarSpan>? on = null) =>
            TaskbarSpace.Place(bar, on ?? items, left, wanted, offset, minimum: 30, scaling: 1, useful: 150)!;
        Assert.Equal(new BarSpot(1041, 1319, AlignRight: true, Anchor: 1319), Place(left: false, wanted: 200, offset: 0));
        Assert.Equal(1119, Place(left: false, wanted: 200, offset: 0).XFor(200));
        Assert.Equal(1069, Place(left: false, wanted: 200, offset: 50).XFor(200));
        // dragged over the programs: the nearest free place instead
        Assert.Equal(1041, Place(left: false, wanted: 200, offset: 250).XFor(200));
        // too wide for the right: it stays on its side, the rest goes into "+n" – never jumping to the other side
        var right = Place(left: false, wanted: 600, offset: 0);
        Assert.Equal((1041, 1319), (right.Left, right.Right));
        Assert.Equal(1119, right.XFor(200));
        Assert.Equal(1041, right.XFor(700));
        // its side has no room for even one widget (and "+n"): the nearest place that has
        var crowded = TaskbarSpace.Merge([.. items, new(1060, 1250)]);
        Assert.Equal((8, 496), (Place(left: false, wanted: 600, offset: 0, crowded).Left, Place(left: false, wanted: 600, offset: 0, crowded).Right));
        // nowhere room for a widget: the widest place, for "+n" alone
        var least = TaskbarSpace.Place(bar, items, left: false, wanted: 600, offset: 0, minimum: 30, scaling: 1, useful: 500)!;
        Assert.Equal((8, 496), (least.Left, least.Right));
        // the shown part stays where the person put it, as far as the place allows
        Assert.Equal(238, Place(left: true, wanted: 600, offset: 230).XFor(200));
        Assert.Equal(296, Place(left: true, wanted: 600, offset: 400).XFor(200));
        // left: at the left end
        Assert.Equal(new BarSpot(8, 496, AlignRight: false, Anchor: 8), Place(left: true, wanted: 200, offset: 0));
        Assert.Equal(8, Place(left: true, wanted: 200, offset: 0).XFor(200));

        // Windows 11 left-aligned (or Windows 10): Start and the programs from the left end – "left" goes right after the programs
        var leftAligned = TaskbarSpace.Merge([new(12, 57), new(57, 400)]);
        Assert.Equal(406, Place(left: true, wanted: 200, offset: 0, leftAligned).XFor(200));
        // the widgets of Windows on the left of a centred task bar: "left" goes after them
        Assert.Equal(166, Place(left: true, wanted: 200, offset: 0, [new(0, 160), .. items]).XFor(200));

        // what the task bar shows is not known: where the setting says, as before
        Assert.Equal(1089, TaskbarSpace.Place(bar, null, left: false, wanted: 200, offset: 30, minimum: 30, scaling: 1)!.XFor(200));
        Assert.Equal(23, TaskbarSpace.Place(bar, null, left: true, wanted: 200, offset: 15, minimum: 30, scaling: 1)!.XFor(200));
        // a full task bar: no room at all
        Assert.Null(TaskbarSpace.Place(bar, [new(0, 1327)], left: false, wanted: 200, offset: 0, minimum: 30, scaling: 1));

        // at 150 %: the distances grow with the screen
        var scaled = new TaskbarInfo(0, 1008, 2304, 1080, TaskbarEdge.Bottom, 1990, IsAutoHide: false);
        Assert.Equal((12, 1978), TaskbarSpace.Ends(scaled, 1.5));

        // full screen: a window without a title bar covering the whole screen – not the desktop after Win+D, not a maximized window
        var screen = new TaskbarSpan(0, 1920);
        Assert.True(TaskbarSpace.IsFullScreen("Chrome_WidgetWin_1", framed: false, new(0, 1920), 0, 1080, screen, 0, 1080));
        Assert.True(TaskbarSpace.IsFullScreen("UnrealWindow", framed: false, new(-8, 1928), -8, 1088, screen, 0, 1080));
        // a remote desktop over two screens covers the task bar's screen, too
        Assert.True(TaskbarSpace.IsFullScreen("TscShellContainerClass", framed: false, new(-2560, 1920), 0, 1440, screen, 0, 1080));
        Assert.False(TaskbarSpace.IsFullScreen("WorkerW", framed: false, new(0, 1920), 0, 1080, screen, 0, 1080));
        Assert.False(TaskbarSpace.IsFullScreen("Progman", framed: false, new(0, 1920), 0, 1080, screen, 0, 1080));
        Assert.False(TaskbarSpace.IsFullScreen("XamlExplorerHostIslandWindow", framed: false, new(0, 1920), 0, 1080, screen, 0, 1080));
        // maximized: the task bar stays free – and under a task bar that hides itself the title bar tells it apart
        Assert.False(TaskbarSpace.IsFullScreen("Chrome_WidgetWin_1", framed: true, new(-8, 1928), -8, 1040, screen, 0, 1080));
        Assert.False(TaskbarSpace.IsFullScreen("Notepad", framed: true, new(-8, 1928), -8, 1088, screen, 0, 1080));
        Assert.False(TaskbarSpace.IsFullScreen("Notepad", framed: true, new(100, 900), 100, 700, screen, 0, 1080));
        // a window on the other screen only
        Assert.False(TaskbarSpace.IsFullScreen("VLC", framed: false, new(1920, 4480), 0, 1440, screen, 0, 1080));

        // what Windows put the task bar behind: whatever its style, as long as it covers the whole screen of the task bar
        Assert.True(TaskbarSpace.Covers(new(0, 1920), 0, 1080, screen, 0, 1080));
        Assert.True(TaskbarSpace.Covers(new(-2560, 1920), 0, 1440, screen, 0, 1080));
        Assert.False(TaskbarSpace.Covers(new(-8, 1928), -8, 1040, screen, 0, 1080));
        Assert.False(TaskbarSpace.Covers(new(1920, 4480), 0, 1440, screen, 0, 1080));

        // overlays over the whole screen (click-through or never activated) are no program in full screen
        Assert.True(TaskbarSpace.IsOverlay(0x08280028));
        Assert.True(TaskbarSpace.IsOverlay(0x20));
        Assert.False(TaskbarSpace.IsOverlay(0x00000110));
        Assert.False(TaskbarSpace.IsOverlay(0x8));

        // dropped after dragging: the nearer end and the distance from it
        Assert.Equal((true, 92), TaskbarSpace.SideOf(bar, 100, 200, 1));
        Assert.Equal((false, 119), TaskbarSpace.SideOf(bar, 1000, 200, 1));
        Assert.Equal((false, 0), TaskbarSpace.SideOf(bar, 1200, 200, 1));
    }

    [Fact]
    public void The_battery_of_a_mac_is_read_from_pmset()
    {
        var charging = SystemStats.ParsePmset("Now drawing from 'AC Power'\n -InternalBattery-0 (id=4653155)\t85%; charging; 1:23 remaining present: true");
        Assert.Equal(new BatteryState(85, true, true, new TimeSpan(1, 23, 0)), charging);
        var battery = SystemStats.ParsePmset("Now drawing from 'Battery Power'\n -InternalBattery-0 (id=4653155)\t42%; discharging; (no estimate) present: true");
        Assert.Equal(new BatteryState(42, false, false, null), battery);
        Assert.Null(SystemStats.ParsePmset("Now drawing from 'AC Power'"));
    }

    // ---- The engine ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_engine_reads_every_shown_widget_keeps_a_curve_per_value_follows_changes_and_pauses()
    {
        var cpu = WidgetService.Create(Widget("CPU") with { IntervalSeconds = 1 });
        var paused = WidgetService.Create(Widget("Pausiert") with { IsEnabled = false });
        var network = WidgetService.Create(Widget("Netz", Computer(SystemMetric.Network), Computer(SystemMetric.NetworkUp)) with { IntervalSeconds = 1 });
        var changes = new List<ReadingChange>();
        WidgetEngine.ReadingChanged += (_, change) =>
        {
            lock (changes)
            {
                changes.Add(change);
            }
        };
        var widgetsChanged = 0;
        WidgetEngine.WidgetsChanged += (_, _) => Interlocked.Increment(ref widgetsChanged);
        WidgetEngine.Start();
        Assert.Equal([cpu.Id, network.Id], WidgetEngine.Widgets.Select(widget => widget.Id));
        await Until(() => WidgetEngine.HistoryOf(cpu.Id).Count >= 2 && WidgetEngine.HistoryOf(network.Id).Count >= 1);
        Assert.Equal("23 %", WidgetEngine.ReadingOf(cpu.Id)!.Text);
        Assert.Null(WidgetEngine.ReadingOf(paused.Id));
        Assert.Equal(["0", "1"], WidgetEngine.HistoryOf(network.Id)[0].Numbers.Keys.Order());
        Assert.Equal(23.8, Math.Round(WidgetEngine.HistoryOf(network.Id)[0].Value2!.Value, 1));
        WidgetService.Delete(network.Id);

        // a new widget, a hidden one, a changed one: the engine follows at once
        var memory = WidgetService.Create(Widget("RAM", Computer(SystemMetric.Memory)));
        await Until(() => WidgetEngine.ReadingOf(memory.Id) is not null);
        Assert.Equal(["CPU", "RAM"], WidgetEngine.Widgets.Select(widget => widget.Name));
        WidgetService.SetHiddenHere(cpu.Id, true);
        Assert.Equal(["RAM"], WidgetEngine.Widgets.Select(widget => widget.Name));
        Assert.Null(WidgetEngine.ReadingOf(cpu.Id));
        WidgetService.Update(memory.Id, WidgetService.ToInput(memory) with { Look = new() { Label = "Speicher" } });
        await Until(() => WidgetEngine.ReadingOf(memory.Id)?.Text == "Speicher 69 %");
        Assert.True(widgetsChanged >= 3);

        // paused: nothing is read until it goes on; "Aktualisieren" still reads
        WidgetEngine.SetPaused(true);
        await Task.Delay(300);
        int count;
        lock (changes)
        {
            count = changes.Count;
        }

        await Task.Delay(1300);
        lock (changes)
        {
            Assert.Equal(count, changes.Count);
        }

        await WidgetEngine.RefreshAsync(memory.Id);
        lock (changes)
        {
            Assert.Equal(count + 1, changes.Count);
        }

        WidgetEngine.SetPaused(false);
        WidgetEngine.Stop();
    }

    [Fact]
    public async Task A_widget_turning_red_is_reported_with_the_status_it_had()
    {
        var cpu = WidgetService.Create(Widget("CPU", Cpu(new() { CriticalAbove = 90 })) with { IntervalSeconds = 60 });
        var reported = new List<ReadingChange>();
        WidgetEngine.ReadingChanged += (_, change) => reported.Add(change);
        WidgetEngine.Start();
        await Until(() => reported.Count >= 1);
        SystemStats.ForTests = new SystemStatsFake { CpuLoad = 97 };
        await WidgetEngine.RefreshAsync(cpu.Id);
        var change = reported.Last();
        Assert.Equal((WidgetStatus.Ok, WidgetStatus.Critical), (change.Previous, change.Reading.Status));
        Assert.Equal(WidgetColor.Red, change.Reading.Segments.Last().Color);
        WidgetEngine.Stop();
    }

    private static void Field(string field, Action action) => Assert.Equal(field, Assert.Throws<BusinessException>(action).Field);

    private static async Task Until(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(15))
        {
            await Task.Delay(30);
        }

        Assert.True(condition(), "the condition did not hold within 15 s");
    }
}
