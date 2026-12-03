using System.Text.Json;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Tests;

/// <summary>
/// The business layer: the rules of widgets and data sources, the templates, the format of values (groups, colours, thresholds, numbers), the
/// JSON paths, the output of scripts, every source against <see cref="FakeServer"/> and the values of a computer from the test, the trust of
/// scripts, the actions, the policies and the engine that keeps the widgets up to date.
/// </summary>
public sealed class CoreTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    // ---- Widgets and data sources ----------------------------------------------------------------------------------------

    [Fact]
    public void A_widget_needs_a_free_name_and_what_its_source_needs_and_errors_name_their_field()
    {
        Field("Name", () => WidgetService.Create(new WidgetInput { Name = " " }));
        WidgetService.Create(new WidgetInput { Name = "CPU", Source = WidgetSource.System });
        Field("Name", () => WidgetService.Create(new WidgetInput { Name = "cpu", Source = WidgetSource.System }));
        Field("IntervalSeconds", () => WidgetService.Create(new WidgetInput { Name = "Schnell", IntervalSeconds = 0 }));
        Field("Connection", () => WidgetService.Create(new WidgetInput { Name = "HA", Source = WidgetSource.HomeAssistant, HomeAssistant = new() { Entities = ["light.a"] } }));
        var home = _data.AddHomeAssistant();
        Field("Entities", () => WidgetService.Create(new WidgetInput { Name = "HA", Source = WidgetSource.HomeAssistant, HomeAssistant = new() { ConnectionId = home.Id } }));
        Field("Entities", () => WidgetService.Create(new WidgetInput { Name = "HA", Source = WidgetSource.HomeAssistant, HomeAssistant = new() { ConnectionId = home.Id, Entities = ["Licht Küche"] } }));
        Field("Domain", () => WidgetService.Create(new WidgetInput { Name = "HA", Source = WidgetSource.HomeAssistant, HomeAssistant = new() { ConnectionId = home.Id, Mode = HomeAssistantMode.Count, Domain = "Licht!" } }));
        Field("WebUrl", () => WidgetService.Create(new WidgetInput { Name = "Web", Source = WidgetSource.Web, Web = new() { Url = "ftp://x" } }));
        Field("JsonPath", () => WidgetService.Create(new WidgetInput { Name = "Web", Source = WidgetSource.Web, Web = new() { Url = "https://api.test/status", JsonPath = "data..x" } }));
        Field("WebSecret", () => WidgetService.Create(new WidgetInput { Name = "Web", Source = WidgetSource.Web, Web = new() { Url = "https://api.test/secret", HeaderName = "X-Api-Key" } }));
        Field("Script", () => WidgetService.Create(new WidgetInput { Name = "Skript", Source = WidgetSource.Script }));
        Field("PingHost", () => WidgetService.Create(new WidgetInput { Name = "Ping", Source = WidgetSource.Ping, Ping = new() { Host = "a b" } }));
        Field("TimeZone", () => WidgetService.Create(new WidgetInput { Name = "Uhr", Source = WidgetSource.Clock, Clock = new() { TimeZone = "Mars/Olympus" } }));
        Field("Thresholds", () => WidgetService.Create(new WidgetInput { Name = "Schwelle", Look = new() { WarningAbove = 90, CriticalAbove = 80 } }));
        Field("Click", () => WidgetService.Create(new WidgetInput { Name = "Klick", Click = new() { Kind = ActionKind.OpenUrl, Target = "javascript:alert(1)" } }));
        Field("QuickActions", () => WidgetService.Create(new WidgetInput { Name = "Aktion", QuickActions = [new() { Kind = ActionKind.Refresh }] }));
        Field("QuickActions", () => WidgetService.Create(new WidgetInput { Name = "Dienst", QuickActions = [new() { Kind = ActionKind.HomeAssistantService, Label = "x", Target = "toggle" }] }));
        Assert.Single(WidgetService.List());
    }

    [Fact]
    public void Widgets_keep_the_order_of_the_bar_and_move_duplicate_pause_and_hide_on_this_computer_only()
    {
        var a = WidgetService.Create(new WidgetInput { Name = "A" });
        var b = WidgetService.Create(new WidgetInput { Name = "B" });
        var c = WidgetService.Create(new WidgetInput { Name = "C" });
        Assert.Equal(["A", "B", "C"], WidgetService.List().Select(widget => widget.Name));

        WidgetService.Move(c.Id, -1);
        Assert.Equal(["A", "C", "B"], WidgetService.List().Select(widget => widget.Name));
        WidgetService.MoveTo(b.Id, 0);
        Assert.Equal(["B", "A", "C"], WidgetService.List().Select(widget => widget.Name));

        var copy = WidgetService.Duplicate(a.Id);
        Assert.Equal("A (Kopie)", copy.Name);
        Assert.Equal(["B", "A", "A (Kopie)", "C"], WidgetService.List().Select(widget => widget.Name));
        Assert.Equal("A (Kopie 2)", WidgetService.Duplicate(a.Id).Name);

        WidgetService.SetEnabled(b.Id, false);
        WidgetService.SetHiddenHere(c.Id, true);
        Assert.Equal(["A", "A (Kopie 2)", "A (Kopie)"], WidgetService.Shown().Select(widget => widget.Name).Order());
        Assert.Contains(c.Id, SettingsService.Get().HiddenWidgets);
        Assert.DoesNotContain("hidden", BarStore.ReadData(EntityKind.Widget, c.Id)!, StringComparison.OrdinalIgnoreCase);
        WidgetService.SetHiddenHere(c.Id, false);
        Assert.Contains(WidgetService.Shown(), widget => widget.Id == c.Id);

        var windowsOnly = WidgetService.Create(new WidgetInput { Name = "Nur Windows", Platforms = WidgetPlatforms.Windows });
        Assert.Equal(OperatingSystem.IsWindows(), WidgetService.Shown().Any(widget => widget.Id == windowsOnly.Id));

        WidgetService.Delete(c.Id);
        Assert.DoesNotContain(WidgetService.List(), widget => widget.Id == c.Id);
        Assert.Throws<BusinessException>(() => WidgetService.Delete(c.Id));
    }

    [Fact]
    public void A_data_source_keeps_its_secret_on_this_computer_and_cannot_go_while_widgets_read_from_it()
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

        var widget = WidgetService.Create(new WidgetInput { Name = "Lichter", Source = WidgetSource.HomeAssistant, HomeAssistant = new() { ConnectionId = home.Id, Mode = HomeAssistantMode.Count } });
        var refused = Assert.Throws<BusinessException>(() => ConnectionService.Delete(home.Id));
        Assert.Contains("„Lichter“", refused.Message, StringComparison.Ordinal);
        WidgetService.Delete(widget.Id);
        ConnectionService.Delete(home.Id);
        Assert.Empty(ConnectionService.List());
        Assert.Null(SecretService.Read(ConnectionService.SecretKey(home.Id)));
    }

    [Fact]
    public async Task The_test_of_a_data_source_says_what_it_found_before_it_is_saved()
    {
        var found = await ConnectionService.TestAsync(new ConnectionInput { Name = "HA", Kind = ConnectionKind.HomeAssistant, Url = "http://ha.test:8123", Secret = FakeServer.HomeAssistantToken }, null);
        Assert.Equal("Verbunden mit Zuhause · Home Assistant 2026.11.2 · 7 Entitäten", found);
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
    public void Every_template_makes_a_valid_widget_and_takes_the_first_data_source_of_its_kind()
    {
        Assert.True(TemplateService.All.Count >= 20);
        Assert.Equal(TemplateService.All.Count, TemplateService.All.Select(template => template.Id).Distinct().Count());
        Assert.All(TemplateService.All, template => Assert.Contains(template.Category, TemplateService.Categories));
        var home = _data.AddHomeAssistant();
        var unifi = _data.AddUniFi();
        foreach (var template in TemplateService.All)
        {
            var input = TemplateService.InputFor(template);
            var widget = WidgetService.Create(input);
            Assert.Equal(template.Id, widget.TemplateId);
            Assert.Equal(1, TemplateService.UsedBy(template.Id));
        }

        var wan = WidgetService.List().Single(widget => widget.TemplateId == "unifi-wan");
        Assert.Equal(unifi.Id, wan.UniFi.ConnectionId);
        Assert.Equal("https://unifi.test", wan.QuickActions.Single(action => action.Kind == ActionKind.OpenUrl).Target);
        Assert.Equal(home.Id, WidgetService.List().Single(widget => widget.TemplateId == "ha-lights").HomeAssistant.ConnectionId);

        // a second widget from the same template gets a free name
        Assert.Equal("CPU-Last 2", TemplateService.InputFor(TemplateService.Find("cpu-load")!).Name);
    }

    // ---- Format, numbers, paths, script output ------------------------------------------------------------------------------

    [Fact]
    public void The_format_makes_groups_in_their_colours_and_thresholds_turn_the_value_amber_or_red()
    {
        var widget = WidgetService.Preview(new WidgetInput
        {
            Name = "WAN",
            Look = new() { Label = "WAN", ValueColor = WidgetColor.Green, SecondColor = WidgetColor.Blue, WarningAbove = 100, CriticalAbove = 200 },
        }, null);
        var value = new SourceValue { Value = 124.56, Value2 = 23.8, Unit = "Mbit/s", DefaultDecimals = 1, DefaultFormat = "↓ {value} {unit}|↑ {value2} {unit}" };
        var reading = WidgetFormat.Compose(widget, value, AppClock.UtcNow);
        Assert.Equal(["WAN", "↓ 124,6 Mbit/s", "↑ 23,8 Mbit/s"], reading.Segments.Select(segment => segment.Text));
        Assert.Equal([WidgetColor.Default, WidgetColor.Amber, WidgetColor.Blue], reading.Segments.Select(segment => segment.Color));
        Assert.Equal(WidgetStatus.Warning, reading.Status);
        Assert.Equal("WAN ↓ 124,6 Mbit/s ↑ 23,8 Mbit/s", reading.Text);

        Assert.Equal(WidgetStatus.Critical, WidgetFormat.Compose(widget, value with { Value = 250 }, AppClock.UtcNow).Status);
        Assert.Equal(WidgetColor.Green, WidgetFormat.Compose(widget, value with { Value = 50 }, AppClock.UtcNow).Segments[1].Color);

        // an own format, no unit, fixed decimals; low is bad (battery)
        var battery = WidgetService.Preview(new WidgetInput { Name = "Akku", Look = new() { Format = "{value}{unit} Akku", ShowUnit = false, Decimals = 0, WarningAbove = 25, CriticalAbove = 10, LowIsBad = true } }, null);
        var low = WidgetFormat.Compose(battery, new SourceValue { Value = 9.4, Unit = "%" }, AppClock.UtcNow);
        Assert.Equal("9 Akku", low.Text);
        Assert.Equal(WidgetStatus.Critical, low.Status);
        Assert.Equal(WidgetStatus.Ok, WidgetFormat.Compose(battery, new SourceValue { Value = 80 }, AppClock.UtcNow).Status);

        // a source that failed: a dash and the reason
        var failed = WidgetFormat.Failed(widget, "Keine Verbindung", AppClock.UtcNow);
        Assert.Equal("WAN –", failed.Text);
        Assert.Equal(WidgetStatus.Error, failed.Status);
        Assert.Equal("WAN: Keine Verbindung", failed.Tooltip);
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
    public void The_output_of_a_script_is_text_a_number_with_its_unit_or_json()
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
    }

    // ---- Sources -------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task This_computer_gives_load_temperature_memory_network_disk_battery_and_uptime()
    {
        async Task<WidgetReading> Read(SystemMetric metric, string target = "") =>
            await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput { Name = "System", Source = WidgetSource.System, System = new() { Metric = metric, Target = target } }, null));

        Assert.Equal("23 %", (await Read(SystemMetric.CpuLoad)).Text);
        Assert.Equal("52°C", (await Read(SystemMetric.CpuTemperature)).Text);
        var memory = await Read(SystemMetric.Memory);
        Assert.Equal("69 %", memory.Text);
        Assert.Contains(new ReadingDetail("Gesamt", "16,0 GB"), memory.Details);
        var network = await Read(SystemMetric.Network);
        Assert.Equal("↓ 124,6 Mbit/s ↑ 23,8 Mbit/s", network.Text);
        Assert.Equal((124.6, 23.8), (Math.Round(network.Value!.Value, 1), Math.Round(network.Value2!.Value, 1)));
        Assert.Equal("69 %", (await Read(SystemMetric.Disk, @"C:\")).Text);
        Assert.Equal("84 %", (await Read(SystemMetric.Battery)).Text);
        Assert.Equal("12 T 4 h", (await Read(SystemMetric.Uptime)).Text);

        SystemStats.ForTests = new SystemStatsFake { CpuTemperature = null, Battery = null };
        var temperature = await Read(SystemMetric.CpuTemperature);
        Assert.Equal(WidgetStatus.Error, temperature.Status);
        Assert.Equal("Dieser Computer meldet keine Temperatur.", temperature.Error);
        Assert.Equal("Dieser Computer hat keinen Akku.", (await Read(SystemMetric.Battery)).Error);
    }

    [Fact]
    public async Task Home_assistant_counts_states_reads_one_entity_and_sums_several()
    {
        var home = _data.AddHomeAssistant();
        async Task<WidgetReading> Read(HomeAssistantSourceOptions options, WidgetLook? look = null) =>
            await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput
            {
                Name = "HA", Source = WidgetSource.HomeAssistant, HomeAssistant = options with { ConnectionId = home.Id }, Look = look ?? new(),
            }, null));

        var lights = await Read(new() { Mode = HomeAssistantMode.Count, Domain = "light", CountedState = "on" }, new() { Label = "HA:", Format = "{value} Lichter an" });
        Assert.Equal("HA: 2 Lichter an", lights.Text);
        Assert.Equal("Küche, Flur", lights.Tooltip);
        var temperature = await Read(new() { Entities = ["sensor.wohnzimmer_temperatur"] });
        Assert.Equal("21,5 °C", temperature.Text);
        Assert.Contains(new ReadingDetail("Entität", "Wohnzimmer Temperatur"), temperature.Details);
        var power = await Read(new() { Mode = HomeAssistantMode.Sum, Entities = ["sensor.buero_leistung", "sensor.tv_leistung"] });
        Assert.Equal("500 W", power.Text);
        var light = await Read(new() { Entities = ["light.bad"] });
        Assert.Equal("aus", light.Text);
        var unavailable = await Read(new() { Entities = ["switch.kaffee"] });
        Assert.Equal(("nicht verfügbar", WidgetStatus.Warning), (unavailable.Text, unavailable.Status));
        var missing = await Read(new() { Entities = ["sensor.gibt_es_nicht"] });
        Assert.Equal("Die Entität sensor.gibt_es_nicht gibt es in Home Assistant nicht.", missing.Error);
        Assert.All(_data.Server.Requests, request => Assert.Equal($"Bearer {FakeServer.HomeAssistantToken}", request.Authorization));

        // the token went from this computer: the widget says so
        ConnectionService.Update(home.Id, ConnectionService.ToInput(home) with { Secret = "falsch" });
        Assert.Equal("Home Assistant lehnt das Zugriffstoken ab (abgelaufen oder gelöscht?).", (await Read(new() { Entities = ["light.bad"] })).Error);
    }

    [Fact]
    public async Task UniFi_signs_in_once_keeps_the_session_signs_in_again_when_it_expired_and_also_takes_an_api_key()
    {
        var unifi = _data.AddUniFi();
        Widget Widget(Connection connection, UniFiMetric metric) =>
            WidgetService.Preview(new WidgetInput { Name = "UniFi", Source = WidgetSource.UniFi, UniFi = new() { ConnectionId = connection.Id, Metric = metric } }, null);

        var wan = await WidgetEngine.ReadOnceAsync(Widget(unifi, UniFiMetric.WanThroughput));
        Assert.Equal("↓ 124,6 Mbit/s ↑ 23,8 Mbit/s", wan.Text);
        Assert.Contains(new ReadingDetail("IP", "203.0.113.42"), wan.Details);
        Assert.Contains(new ReadingDetail("Latenz", "8 ms"), wan.Details);
        Assert.Contains(new ReadingDetail("Uptime", "12 T 3 h"), wan.Details);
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
    public async Task A_web_widget_reads_a_json_path_or_the_first_line_and_sends_its_secret_header()
    {
        async Task<WidgetReading> Read(WebSourceOptions options, string secret = "", WidgetLook? look = null) =>
            await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput { Name = "Web", Source = WidgetSource.Web, Web = options, WebSecret = secret, Look = look ?? new() }, null));

        Assert.Equal("21,5", (await Read(new() { Url = "https://api.test/status", JsonPath = "data.items[1].value" })).Text);
        Assert.Equal("ok", (await Read(new() { Url = "https://api.test/status", JsonPath = "data.state" })).Text);
        Assert.Equal("7 1", (await Read(new() { Url = "https://api.test/status", JsonPath = "count", SecondJsonPath = "data.items[0].value" })).Text);
        Assert.Equal("42 Besucher heute", (await Read(new() { Url = "https://api.test/text" })).Text);
        Assert.Equal("„data.nichts“ steht nicht in der Antwort.", (await Read(new() { Url = "https://api.test/status", JsonPath = "data.nichts" })).Error);
        Assert.StartsWith("Der Dienst antwortet 404", (await Read(new() { Url = "https://api.test/weg", JsonPath = "x" })).Error, StringComparison.Ordinal);

        // a secret header: kept on this computer only, sent with the request
        var widget = WidgetService.Create(new WidgetInput { Name = "Geheim", Source = WidgetSource.Web, Web = new() { Url = "https://api.test/secret", JsonPath = "value", HeaderName = "X-Api-Key" }, WebSecret = FakeServer.ApiKey });
        Assert.DoesNotContain(FakeServer.ApiKey, BarStore.ReadData(EntityKind.Widget, widget.Id)!, StringComparison.Ordinal);
        Assert.Equal(FakeServer.ApiKey, WidgetService.ToInput(widget).WebSecret);
        Assert.Equal("99", (await WidgetEngine.ReadOnceAsync(widget)).Text);

        // a web data source: the path below its address, its header and secret
        var api = ConnectionService.Create(new ConnectionInput { Name = "API", Kind = ConnectionKind.Web, Url = "https://api.test", HeaderName = "X-Api-Key", Secret = FakeServer.ApiKey });
        Assert.Equal("99", (await Read(new() { ConnectionId = api.Id, Url = "/secret", JsonPath = "value" })).Text);
    }

    [Fact]
    public async Task Ping_and_clock_read_without_any_service()
    {
        AppClock.Pin(new DateTimeOffset(2026, 11, 30, 14, 32, 0, TimeSpan.FromHours(1)));
        var ping = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput { Name = "Ping", Source = WidgetSource.Ping, Ping = new() { Host = "1.1.1.1" }, Look = new() { WarningAbove = 10 } }, null));
        Assert.Equal(("12 ms", WidgetStatus.Warning), (ping.Text, ping.Status));
        WidgetSources.PingForTests = _ => null;
        var lost = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput { Name = "Ping", Source = WidgetSource.Ping }, null));
        Assert.Equal(("keine Antwort", WidgetStatus.Critical), (lost.Text, lost.Status));

        var tokyo = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput { Name = "Tokio", Source = WidgetSource.Clock, Clock = new() { Format = "HH:mm", TimeZone = "Asia/Tokyo" } }, null));
        Assert.Equal("22:32", tokyo.Text);
    }

    // ---- Scripts and their trust ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_script_runs_from_its_own_file_with_the_variables_and_its_output_becomes_the_widget()
    {
        _data.ProgramAnswer = (_, arguments) =>
        {
            var file = arguments[^1];
            var text = File.ReadAllText(file);
            return new ProcessResult(0, text.Contains("Get-Date", StringComparison.Ordinal) ? """{"text":"ok","value":7,"status":"warning"}""" : "", "");
        };
        // PowerShell on Windows; on a Mac the shell (a Mac may have no PowerShell 7)
        var shell = OperatingSystem.IsWindows() ? ScriptShell.PowerShell : ScriptShell.Shell;
        var widget = WidgetService.Create(new WidgetInput { Name = "Skript", Source = WidgetSource.Script, Script = new() { Shell = shell, Code = "Get-Date" } });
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
            Assert.Equal("/bin/zsh", program);
            Assert.EndsWith(".sh", arguments[^1], StringComparison.Ordinal);
        }

        _data.ProgramAnswer = (_, _) => new ProcessResult(3, "", "Zugriff verweigert\nmehr");
        Assert.Equal("Das Skript endete mit Code 3: Zugriff verweigert", (await WidgetEngine.ReadOnceAsync(widget)).Error);
    }

    [Fact]
    public async Task A_script_from_another_device_runs_only_after_it_was_allowed_here_and_never_against_the_policy()
    {
        _data.ProgramAnswer = (_, _) => new ProcessResult(0, "17", "");
        // as if it came from the cloud: the record is stored without the trust of this computer
        var widget = new Widget
        {
            Name = "Fremd", Source = WidgetSource.Script, Script = new() { Code = "Get-Process | Measure" }, CreateDate = AppClock.UtcNow, UpdateDate = AppClock.UtcNow,
        };
        BarStore.Save(widget, SyncState.Synced);
        Assert.False(ScriptTrust.IsTrusted(widget));
        var refused = await WidgetEngine.ReadOnceAsync(widget);
        Assert.Contains("kam von einem anderen Gerät", refused.Error, StringComparison.Ordinal);
        Assert.Empty(_data.Programs);

        WidgetService.TrustScripts(widget.Id);
        Assert.Equal("17", (await WidgetEngine.ReadOnceAsync(widget)).Text);

        // a changed script is a new script
        var changed = widget with { Script = new() { Code = "Remove-Item C:\\ -Recurse" }, UpdateDate = AppClock.UtcNow.AddMinutes(1) };
        BarStore.Save(changed, SyncState.Synced);
        Assert.False(ScriptTrust.IsTrusted(changed));
        Assert.Equal(WidgetStatus.Error, (await WidgetEngine.ReadOnceAsync(changed)).Status);

        // a script written here (the form) is trusted at once – unless an administrator forbids scripts
        var own = WidgetService.Create(new WidgetInput { Name = "Eigen", Source = WidgetSource.Script, Script = new() { Code = "42" } });
        Assert.True(ScriptTrust.IsTrusted(own));
        AccessPolicy.UsePolicyReaderForTests(name => name == "DisableScripts");
        Assert.Equal("Skripte wurden von einem Administrator gesperrt (Richtlinie DisableScripts).", (await WidgetEngine.ReadOnceAsync(own)).Error);
        Assert.Throws<BusinessException>(() => WidgetService.TrustScripts(widget.Id));
        var (test, _) = await WidgetEngine.TestAsync(WidgetService.ToInput(own), own.Id);
        Assert.Equal(WidgetStatus.Error, test.Status);
    }

    [Fact]
    public async Task The_form_tests_a_script_as_it_is_written_and_shows_what_it_answered()
    {
        _data.ProgramAnswer = (_, _) => new ProcessResult(0, "Build OK", "");
        var input = new WidgetInput { Name = "Neu", Source = WidgetSource.Script, Script = new() { Code = "echo Build OK" }, Look = new() { ValueColor = WidgetColor.Green } };
        var (reading, value) = await WidgetEngine.TestAsync(input, null);
        Assert.Equal("Build OK", reading.Text);
        Assert.Equal("Build OK", value!.Text);
        Assert.Equal(WidgetColor.Green, reading.Segments.Single().Color);
        Assert.Throws<BusinessException>(() => WidgetEngine.TestAsync(input with { Script = new() { Code = "" } }, null).GetAwaiter().GetResult());
    }

    // ---- Actions ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Actions_open_addresses_start_trusted_programs_run_scripts_and_call_home_assistant()
    {
        var home = _data.AddHomeAssistant();
        var widget = WidgetService.Create(new WidgetInput
        {
            Name = "Licht", Source = WidgetSource.HomeAssistant, HomeAssistant = new() { ConnectionId = home.Id, Entities = ["light.kueche"] },
            Click = new() { Kind = ActionKind.OpenUrl, Target = "https://ha.test:8123/lovelace" },
            QuickActions =
            [
                new() { Kind = ActionKind.HomeAssistantService, Label = "Aus", Target = "light.turn_off", Argument = "light.kueche" },
                new() { Kind = ActionKind.OpenProgram, Label = "Notepad", Target = "notepad.exe", Argument = "notiz.txt" },
                new() { Kind = ActionKind.RunScript, Label = "Skript", Code = "echo hallo" },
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
        var widget = WidgetService.Create(new WidgetInput { Name = "Web", Source = WidgetSource.Web, Web = new() { Url = "https://api.test/status", JsonPath = "count" } });
        AccessPolicy.UsePolicyReaderForTests(name => name == "LockConfiguration");
        Assert.Throws<BusinessException>(() => WidgetService.Create(new WidgetInput { Name = "Neu" }));
        Assert.Throws<BusinessException>(() => WidgetService.Delete(widget.Id));
        Assert.Throws<BusinessException>(() => SettingsService.Update(settings => settings with { FontSize = 14 }));
        Assert.Throws<BusinessException>(() => _data.AddHomeAssistant());

        AccessPolicy.UsePolicyReaderForTests(name => name == "DisableNetwork");
        var reading = await WidgetEngine.ReadOnceAsync(widget);
        Assert.Equal("Widgets aus dem Netzwerk wurden von einem Administrator gesperrt (Richtlinie DisableNetwork).", reading.Error);
        Assert.Empty(_data.Server.Requests);
        Assert.Equal(WidgetStatus.Ok, (await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput { Name = "CPU" }, null))).Status);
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
        var widget = WidgetService.Create(new WidgetInput { Name = "S", Source = WidgetSource.Script, Script = new() { Code = "1" } });
        WidgetService.SetHiddenHere(widget.Id, true);
        SettingsService.Update(settings => settings with { TrustedScripts = [], HiddenWidgets = [] });
        Assert.True(ScriptTrust.IsTrusted(widget));
        Assert.True(WidgetService.IsHiddenHere(widget.Id));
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
    public async Task The_engine_reads_every_shown_widget_keeps_a_curve_follows_changes_and_pauses()
    {
        var cpu = WidgetService.Create(new WidgetInput { Name = "CPU", IntervalSeconds = 1 });
        var paused = WidgetService.Create(new WidgetInput { Name = "Pausiert", IsEnabled = false });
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
        Assert.Equal([cpu.Id], WidgetEngine.Widgets.Select(widget => widget.Id));
        await Until(() => WidgetEngine.HistoryOf(cpu.Id).Count >= 2);
        Assert.Equal("23 %", WidgetEngine.ReadingOf(cpu.Id)!.Text);
        Assert.Null(WidgetEngine.ReadingOf(paused.Id));

        // a new widget, a hidden one, a changed one: the engine follows at once
        var memory = WidgetService.Create(new WidgetInput { Name = "RAM", System = new() { Metric = SystemMetric.Memory } });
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
        var cpu = WidgetService.Create(new WidgetInput { Name = "CPU", IntervalSeconds = 60, Look = new() { CriticalAbove = 90 } });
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
