using System.Text.Json;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Tests;

/// <summary>
/// The sync with MatCloud's general sync against <see cref="FakeCloud"/>: two computers (two data folders and computer names) that keep their
/// widgets and data sources the same – new, changed, deleted – while the tokens, passwords, secret headers, the trust of scripts and the widgets a
/// computer hides stay on it; the sign-in with a password and in the browser.
/// </summary>
public sealed class SyncTests : IDisposable
{
    private const string Server = "https://cloud.example.test";

    private readonly TestData _data = new();
    private readonly FakeCloud _cloud = new();
    private readonly Device _anna;
    private readonly Device _laptop;

    public SyncTests()
    {
        CloudClient.HandlerForTests = () => _cloud;
        _anna = new Device(Path.Combine(_data.Folder, "anna-pc"), "ANNA-PC");
        _laptop = new Device(Path.Combine(_data.Folder, "laptop"), "LAPTOP");
    }

    public void Dispose()
    {
        AppInfo.Pin(null);
        _data.Dispose();
    }

    [Fact]
    public async Task Two_computers_share_widgets_and_data_sources_but_never_a_secret_the_trust_or_what_is_hidden()
    {
        _anna.Use();
        var home = ConnectionService.Create(new ConnectionInput { Name = "Zuhause", Kind = ConnectionKind.HomeAssistant, Url = "http://ha.test:8123", Secret = "ha-token-geheim" });
        var lights = WidgetService.Create(Inputs.Widget("Lichter",
                Inputs.HomeAssistant(home.Id, new() { Mode = HomeAssistantMode.Count }, new() { Format = "{value} Lichter an", Color = WidgetColor.FromRgb(255, 200, 0) }),
                Inputs.Entity(home.Id, "light.kueche", label: "Küche"))
            with
            {
                Look = new() { Icon = "lightbulb", Label = "HA:", Visual = WidgetVisual.Bars, Background = WidgetColor.FromRgb(20, 20, 30, 200) },
                QuickActions = [new() { Kind = ActionKind.HomeAssistantService, Label = "Alle aus", Target = "light.turn_off", Argument = "all" }],
            });
        var script = WidgetService.Create(Inputs.Widget("Skript", Inputs.Script("Get-Date")));
        var api = WidgetService.Create(Inputs.Widget("API", Inputs.Web(new() { Url = "https://api.test/secret", JsonPath = "value", HeaderName = "X-Api-Key" })) with { WebSecret = "rest-geheim" });
        WidgetService.SetHiddenHere(api.Id, true);
        await _anna.ConnectAsync();
        await _anna.SyncAsync();

        await _laptop.ConnectAsync();
        await _laptop.SyncAsync();
        Assert.Equal(["API", "Lichter", "Skript"], WidgetService.List().Select(widget => widget.Name).Order());
        var seenSource = Assert.Single(ConnectionService.List());
        Assert.Equal(("Zuhause", "http://ha.test:8123", false), (seenSource.Name, seenSource.Url, seenSource.HasSecret));
        var seenLights = WidgetService.Get(lights.Id)!;
        Assert.Equal(("HA:", "{value} Lichter an", home.Id, home.Id), (seenLights.Look.Label, seenLights.Values[0].Look.Format, seenLights.Values[0].HomeAssistant.ConnectionId, seenLights.Values[1].HomeAssistant.ConnectionId));
        Assert.Equal((WidgetVisual.Bars, "#C814141E", "#FFC800"), (seenLights.Look.Visual, seenLights.Look.Background.Key, seenLights.Values[0].Look.Color.Key));
        Assert.Equal("light.turn_off", seenLights.QuickActions.Single().Target);

        // what belongs to the first computer stayed there: the token, the secret header, the trust of the script, what it hides
        Assert.Equal("", ConnectionService.SecretOf(home.Id));
        Assert.Equal("", WidgetService.ToInput(WidgetService.Get(api.Id)!).WebSecret);
        Assert.False(ScriptTrust.IsTrusted(WidgetService.Get(script.Id)!));
        Assert.Contains(WidgetService.Shown(), widget => widget.Id == api.Id);
        Assert.DoesNotContain(_cloud.Items.Values, item => item.Data?.Contains("geheim", StringComparison.Ordinal) == true);

        // changed on the laptop, seen on the first computer – with its token, trust and hidden widget still there
        WidgetService.Update(lights.Id, WidgetService.ToInput(seenLights) with { Look = seenLights.Look with { Label = "Licht:" } });
        await _laptop.SyncAsync();
        await _anna.SyncAsync();
        Assert.Equal("Licht:", WidgetService.Get(lights.Id)!.Look.Label);
        Assert.Equal("ha-token-geheim", ConnectionService.SecretOf(home.Id));
        Assert.True(ScriptTrust.IsTrusted(WidgetService.Get(script.Id)!));
        Assert.True(WidgetService.IsHiddenHere(api.Id));

        // the script changed on the laptop: the first computer does not run the new code before it is allowed there
        _laptop.Use();
        WidgetService.Update(script.Id, WidgetService.ToInput(WidgetService.Get(script.Id)!) with { Values = [Inputs.Script("Remove-Item *")] });
        await _laptop.SyncAsync();
        await _anna.SyncAsync();
        Assert.Equal("Remove-Item *", WidgetService.Get(script.Id)!.Values[0].Script.Code);
        Assert.False(ScriptTrust.IsTrusted(WidgetService.Get(script.Id)!));

        // deleted on the first computer, gone on the laptop
        WidgetService.Delete(api.Id);
        await _anna.SyncAsync();
        Assert.False(WidgetService.IsHiddenHere(api.Id));
        await _laptop.SyncAsync();
        Assert.DoesNotContain(WidgetService.List(), widget => widget.Id == api.Id);
    }

    [Fact]
    public async Task The_items_in_the_cloud_are_the_records_as_json_in_their_collections()
    {
        _anna.Use();
        var unifi = ConnectionService.Create(new ConnectionInput
        {
            Name = "UDM", Kind = ConnectionKind.UniFi, Url = "https://unifi.test", UserName = "thixbar", Secret = "pw-geheim", AllowInvalidCertificate = true,
        });
        var widget = WidgetService.Create(Inputs.Widget("WAN",
                Inputs.UniFi(unifi.Id, UniFiMetric.WanThroughput, new() { Color = WidgetColor.Green, WarningAbove = 800 }, "Download"),
                Inputs.UniFi(unifi.Id, UniFiMetric.WanUpload, new() { Color = WidgetColor.Blue }, "Upload"))
            with { IntervalSeconds = 15, Look = new() { Visual = WidgetVisual.Stacked } });
        await _anna.ConnectAsync();
        await _anna.SyncAsync();

        var item = Assert.Single(_cloud.Items.Values, candidate => candidate.Collection == "widgets2");
        Assert.Equal(widget.Id.ToString("D"), item.Key);
        using var json = JsonDocument.Parse(item.Data!);
        var values = json.RootElement.GetProperty("values");
        Assert.Equal(["UniFi", "UniFi"], values.EnumerateArray().Select(value => value.GetProperty("source").GetString()));
        Assert.Equal("WanUpload", values[1].GetProperty("uniFi").GetProperty("metric").GetString());
        Assert.Equal("Green", values[0].GetProperty("look").GetProperty("color").GetString());
        Assert.Equal("Stacked", json.RootElement.GetProperty("look").GetProperty("visual").GetString());
        Assert.Equal(15, json.RootElement.GetProperty("intervalSeconds").GetInt32());
        Assert.False(json.RootElement.TryGetProperty("syncState", out _));

        var source = Assert.Single(_cloud.Items.Values, candidate => candidate.Collection == "connections");
        using var sourceJson = JsonDocument.Parse(source.Data!);
        Assert.Equal("thixbar", sourceJson.RootElement.GetProperty("userName").GetString());
        Assert.True(sourceJson.RootElement.GetProperty("allowInvalidCertificate").GetBoolean());
        Assert.False(sourceJson.RootElement.TryGetProperty("hasSecret", out _));
        Assert.DoesNotContain("pw-geheim", source.Data!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_fritzbox_goes_to_the_other_computer_with_its_user_but_never_its_password()
    {
        _anna.Use();
        var box = ConnectionService.Create(new ConnectionInput { Name = "FRITZ!Box", Kind = ConnectionKind.FritzBox, Url = "http://fritz.box", UserName = "thixbar", Secret = "fritz-geheim" });
        var guest = WidgetService.Create(Inputs.Widget("Gästenetz", Inputs.FritzBox(box.Id, FritzBoxMetric.GuestWifi, label: "Gäste"), Inputs.FritzBox(box.Id, FritzBoxMetric.Throughput)) with
        {
            Look = new() { Visual = WidgetVisual.Switch },
            Click = new() { Kind = ActionKind.FritzBoxGuestNetwork, Target = "toggle" },
            QuickActions = [new() { Kind = ActionKind.FritzBoxGuestNetwork, Label = "Aus", Target = "off" }],
        });
        await _anna.ConnectAsync();
        await _anna.SyncAsync();

        var source = Assert.Single(_cloud.Items.Values, candidate => candidate.Collection == "connections");
        using (var json = JsonDocument.Parse(source.Data!))
        {
            Assert.Equal(("FritzBox", "thixbar", "http://fritz.box"),
                (json.RootElement.GetProperty("kind").GetString(), json.RootElement.GetProperty("userName").GetString(), json.RootElement.GetProperty("url").GetString()));
        }

        var item = Assert.Single(_cloud.Items.Values, candidate => candidate.Collection == "widgets2");
        using (var json = JsonDocument.Parse(item.Data!))
        {
            var values = json.RootElement.GetProperty("values");
            Assert.Equal(["FritzBox", "FritzBox"], values.EnumerateArray().Select(value => value.GetProperty("source").GetString()));
            Assert.Equal(["GuestWifi", "Throughput"], values.EnumerateArray().Select(value => value.GetProperty("fritzBox").GetProperty("metric").GetString()));
            Assert.Equal(("FritzBoxGuestNetwork", "toggle"), (json.RootElement.GetProperty("click").GetProperty("kind").GetString(), json.RootElement.GetProperty("click").GetProperty("target").GetString()));
        }

        Assert.DoesNotContain(_cloud.Items.Values, candidate => candidate.Data?.Contains("geheim", StringComparison.Ordinal) == true);

        await _laptop.ConnectAsync();
        await _laptop.SyncAsync();
        var seen = Assert.Single(ConnectionService.List());
        Assert.Equal((ConnectionKind.FritzBox, "thixbar", false), (seen.Kind, seen.UserName, seen.HasSecret));
        Assert.Equal("", ConnectionService.SecretOf(box.Id));
        var seenGuest = WidgetService.Get(guest.Id)!;
        Assert.Equal((box.Id, FritzBoxMetric.GuestWifi, WidgetVisual.Switch, "off"),
            (seenGuest.Values[0].FritzBox.ConnectionId, seenGuest.Values[0].FritzBox.Metric, seenGuest.Look.Visual, seenGuest.QuickActions.Single().Target));

        // the laptop has no password for it yet: the guest network says so instead of asking the box
        var refused = await Assert.ThrowsAsync<BusinessException>(() => ActionService.RunAsync(seenGuest, seenGuest.Click));
        Assert.Contains("kein Kennwort gespeichert", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Widgets_of_today_have_their_own_collection_widgets_of_0_1_are_still_read_and_a_deletion_reaches_both()
    {
        _anna.Use();
        var widget = WidgetService.Create(Inputs.Widget("Netz", Inputs.Computer(SystemMetric.Network), Inputs.Computer(SystemMetric.NetworkUp)));
        await _anna.ConnectAsync();
        await _anna.SyncAsync();
        Assert.Single(_cloud.Items.Values, item => item.Collection == "widgets2" && item.Key == widget.Id.ToString("D"));
        Assert.DoesNotContain(_cloud.Items.Values, item => item.Collection == "widgets");

        // a computer still on 0.1 writes a widget of its own (one source) into "widgets": it is read as a value
        var oldId = Guid.NewGuid();
        var old = $$"""
            {"id":"{{oldId}}","name":"Alt","isEnabled":true,"position":5,"source":"System","system":{"metric":"Memory","target":""},
             "look":{"label":"RAM","format":"{value} %","valueColor":"Green"},"intervalSeconds":10,"click":{"kind":"ShowDetails"},"quickActions":[]}
            """;
        _cloud.Put("widgets", oldId.ToString("D"), old, DateTimeOffset.UtcNow);
        await _laptop.ConnectAsync();
        await _laptop.SyncAsync();
        var seen = WidgetService.Get(oldId)!;
        Assert.Equal((SystemMetric.Memory, "{value} %", WidgetColor.Green, "RAM"), (seen.Values[0].System.Metric, seen.Values[0].Look.Format, seen.Values[0].Look.Color, seen.Look.Label));
        Assert.Equal(2, WidgetService.Get(widget.Id)!.Values.Count);

        // the computer on 0.1 changes its widget again: followed here, it is still the one of 0.1
        Thread.Sleep(20);
        _cloud.Put("widgets", oldId.ToString("D"), old.Replace("\"Alt\"", "\"Alt 2\""), DateTimeOffset.UtcNow);
        await _laptop.SyncAsync();
        Assert.Equal("Alt 2", WidgetService.Get(oldId)!.Name);

        // edited here with values and controls: a later copy of 0.1 no longer overwrites it
        WidgetService.Update(oldId, WidgetService.ToInput(WidgetService.Get(oldId)!) with { Values = [Inputs.Computer(SystemMetric.Memory), Inputs.Computer(SystemMetric.CpuLoad)] });
        await _laptop.SyncAsync();
        Thread.Sleep(20);
        _cloud.Put("widgets", oldId.ToString("D"), old.Replace("\"Alt\"", "\"Alt 3\""), DateTimeOffset.UtcNow);
        await _laptop.SyncAsync();
        Assert.Equal(("Alt 2", 2), (WidgetService.Get(oldId)!.Name, WidgetService.Get(oldId)!.Values.Count));

        // deleted on the laptop: the tombstone goes into both collections – a computer still on 0.1 drops it too
        Thread.Sleep(20);
        WidgetService.Delete(oldId);
        await _laptop.SyncAsync();
        Assert.True(_cloud.Items[("widgets2", oldId.ToString("D"))].IsDeleted);
        Assert.True(_cloud.Items[("widgets", oldId.ToString("D"))].IsDeleted);
        await _anna.SyncAsync();
        Assert.Null(WidgetService.Get(oldId));
    }

    [Fact]
    public async Task A_widget_of_today_wins_over_a_newer_copy_of_0_1_on_a_computer_that_had_taken_it()
    {
        // a widget of 0.1, edited on Anna's computer with values (widgets2)
        _anna.Use();
        var oldId = Guid.NewGuid();
        var old = $$"""{"id":"{{oldId}}","name":"Netz","source":"System","system":{"metric":"Network"},"look":{"format":"↓ {value} {unit}|↑ {value2} {unit}"},"intervalSeconds":2}""";
        _cloud.Put("widgets", oldId.ToString("D"), old, DateTimeOffset.UtcNow);
        await _anna.ConnectAsync();
        await _anna.SyncAsync();
        Thread.Sleep(20);
        WidgetService.Update(oldId, WidgetService.ToInput(WidgetService.Get(oldId)!) with { Values = [.. WidgetService.Get(oldId)!.Values, Inputs.Ping()] });
        await _anna.SyncAsync();

        // the laptop, still on 0.1 then, moved its copy later (a newer write to "widgets") – then it is updated and reads the cloud again
        await _laptop.ConnectAsync();
        Thread.Sleep(20);
        _cloud.Put("widgets", oldId.ToString("D"), old.Replace("\"intervalSeconds\":2", "\"intervalSeconds\":5"), DateTimeOffset.UtcNow);
        _laptop.Use();
        SettingsService.UpdateCloud(cloud => cloud with { LastRevision = 0, SyncFormat = 0 });
        await _laptop.SyncAsync();
        await _laptop.SyncAsync();
        Assert.Equal(3, WidgetService.Get(oldId)!.Values.Count);

        // and Anna keeps her values too
        await _anna.SyncAsync();
        Assert.Equal(3, WidgetService.Get(oldId)!.Values.Count);
    }

    [Fact]
    public async Task A_widget_of_today_refused_by_a_newer_copy_of_0_1_in_widgets2_goes_up_after_it_instead_of_looping()
    {
        // the widget of 0.1 on both computers
        _anna.Use();
        var oldId = Guid.NewGuid();
        var old = $$"""{"id":"{{oldId}}","name":"Netz","source":"System","system":{"metric":"Memory"},"intervalSeconds":2}""";
        _cloud.Put("widgets", oldId.ToString("D"), old, DateTimeOffset.UtcNow);
        await _anna.ConnectAsync();
        await _anna.SyncAsync();
        await _laptop.ConnectAsync();
        await _laptop.SyncAsync();

        // Anna (offline) gives it a second value; later the laptop changes only its interval – still a widget of 0.1, it goes to widgets2
        _anna.Use();
        Thread.Sleep(20);
        WidgetService.Update(oldId, WidgetService.ToInput(WidgetService.Get(oldId)!) with { Values = [.. WidgetService.Get(oldId)!.Values, Inputs.Ping()] });
        _laptop.Use();
        Thread.Sleep(20);
        WidgetService.SetInterval(oldId, 5);
        await _laptop.SyncAsync();
        Assert.True(JsonDocument.Parse(_cloud.Items[("widgets2", oldId.ToString("D"))].Data!).RootElement.GetProperty("legacy").GetBoolean());

        // Anna comes online: her widget of today wins and nothing waits any more
        await _anna.SyncAsync();
        await _anna.SyncAsync();
        Assert.Empty(BarStore.Pending(1));
        Assert.False(JsonDocument.Parse(_cloud.Items[("widgets2", oldId.ToString("D"))].Data!).RootElement.GetProperty("legacy").GetBoolean());
        await _laptop.SyncAsync();
        Assert.Equal(2, WidgetService.Get(oldId)!.Values.Count);
    }

    [Fact]
    public async Task A_deletion_on_a_computer_still_on_0_1_reaches_the_widgets_of_today_too()
    {
        _anna.Use();
        var widget = WidgetService.Create(Inputs.Widget("Bald weg"));
        await _anna.ConnectAsync();
        await _anna.SyncAsync();
        Assert.False(_cloud.Items[("widgets2", widget.Id.ToString("D"))].IsDeleted);

        // 0.1 deletes it (a tombstone in "widgets" only): this computer drops it and passes the tombstone on to "widgets2"
        _cloud.Put("widgets", widget.Id.ToString("D"), null, DateTimeOffset.UtcNow.AddMinutes(1));
        await _anna.SyncAsync();
        Assert.Null(WidgetService.Get(widget.Id));
        Assert.True(_cloud.Items[("widgets2", widget.Id.ToString("D"))].IsDeleted);
    }

    [Fact]
    public async Task A_computer_coming_from_0_1_reads_the_widgets_of_today_once_more()
    {
        _anna.Use();
        var widget = WidgetService.Create(Inputs.Widget("Neu"));
        await _anna.ConnectAsync();
        await _anna.SyncAsync();

        // the laptop ran 0.1: it counted the cloud as read, but skipped "widgets2" (a collection it did not know)
        await _laptop.ConnectAsync();
        _laptop.Use();
        SettingsService.UpdateCloud(cloud => cloud with { LastRevision = _cloud.Revision, SyncFormat = 0 });
        if (WidgetService.Get(widget.Id) is not null)
        {
            BarStore.Delete(EntityKind.Widget, widget.Id, AppClock.Stamp(), keepTombstone: false);
        }

        await _laptop.SyncAsync();
        Assert.Equal("Neu", WidgetService.Get(widget.Id)?.Name);
        Assert.Equal(CloudSettings.CurrentSyncFormat, SettingsService.Get().Cloud.SyncFormat);
    }

    [Fact]
    public async Task Signing_in_in_the_browser_waits_for_the_code_to_be_confirmed()
    {
        _anna.Use();
        var codes = new List<string>();
        var opened = new List<string>();
        var task = SyncService.ConnectInBrowserAsync(Server, "ANNA-PC", start => codes.Add(start.Code), opened.Add);
        while (codes.Count == 0)
        {
            await Task.Delay(10);
        }

        _cloud.Approve(codes[0]);
        Assert.True(await task);
        Assert.True(SettingsService.Get().Cloud.IsConnected);
        Assert.Single(opened);
        await SyncService.DisconnectAsync();
        Assert.False(SettingsService.Get().Cloud.IsConnected);
    }

    [Fact]
    public async Task A_wrong_password_shows_at_its_field()
    {
        _anna.Use();
        var error = await Assert.ThrowsAsync<BusinessException>(() => SyncService.ConnectAsync(Server, FakeCloud.UserName, "falsch", "ANNA-PC"));
        Assert.Equal("Password", error.Field);
        AccessPolicy.UsePolicyReaderForTests(name => name == "DisableCloud");
        await Assert.ThrowsAsync<BusinessException>(() => SyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "ANNA-PC"));
    }

    /// <summary>One computer: its own data folder and name. <see cref="Use"/> switches the process over to it.</summary>
    private sealed class Device(string folder, string name)
    {
        public void Use()
        {
            SyncService.Stop();
            BarStore.Close();
            AppPaths.UseDirectoryForTests(folder);
            Directory.CreateDirectory(folder);
            SettingsStore.Reset();
            AppInfo.Pin("1.0.0", "release", 1, name);
        }

        public async Task ConnectAsync()
        {
            Use();
            await SyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, name);
            SyncService.Stop(); // the tests sync step by step
        }

        public async Task SyncAsync()
        {
            Use();
            await SyncService.SyncOnceAsync();
        }
    }
}
