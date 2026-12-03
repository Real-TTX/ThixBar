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

        var item = Assert.Single(_cloud.Items.Values, candidate => candidate.Collection == "widgets");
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
