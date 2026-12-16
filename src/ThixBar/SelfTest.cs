using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using MatCloud.Contract;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar;

/// <summary>
/// "ThixBar.exe --self-test &lt;report file&gt;": the published program checks itself – everything trimming or single-file packaging could
/// break silently: JSON of settings, sync and update manifest, SQLite and the store of widgets and data sources, the templates, the values of this
/// computer (asking only), the sources against answers in memory (Home Assistant, UniFi with its sign-in, a REST API with a JSON path, a FRITZ!Box with
/// UPnP, tr64desc.xml, SOAP and digest authentication), a real
/// script (PowerShell on Windows, zsh on macOS), the regular expressions, the protected token store, Windows shortcuts (COM), the task bar, and the
/// windows of the app (main window, the bar, the window and the menu of a widget). It runs in a fresh temporary data folder (Program sets it),
/// writes a report and ends with exit code 0 (all passed) or 1. CI runs it on every Windows build.
/// </summary>
internal static class SelfTest
{
    public const string Argument = "--self-test";

    public static async Task<int> RunAsync(string reportPath)
    {
        // the checks read German texts and the German samples, also on an English runner of CI
        App.ApplyLanguage(MatDesktop.MatLanguage.German);
        var report = new StringBuilder($"ThixBar {AppInfo.Version} self test, data folder {AppPaths.DataDirectory}{Environment.NewLine}");
        var failures = 0;
        TokenStore.UseMemoryForTests(true);

        async Task Check(string name, Func<Task<string>> check)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                var note = await check();
                report.AppendLine($"ok    {name} ({watch.ElapsedMilliseconds} ms){(note.Length > 0 ? " – " + note : "")}");
            }
            catch (Exception exception)
            {
                failures++;
                report.AppendLine($"FAIL  {name}: {exception}");
            }
        }

        await Check("settings (JSON)", () =>
        {
            SettingsService.Update(settings => settings with { Theme = ThemeChoice.Dark, Placement = BarPlacement.FloatingBottomRight, FontSize = 13.5 });
            SettingsStore.Reset();
            var read = SettingsService.Get();
            Ensure(read is { Theme: ThemeChoice.Dark, Placement: BarPlacement.FloatingBottomRight, FontSize: 13.5 }, "settings did not survive a save");
            SettingsService.Update(settings => settings with { Placement = BarPlacement.TaskbarRight, FontSize = 12 });
            return Task.FromResult("");
        });

        await Check("update manifest (JSON)", () =>
        {
            const string json = """{"version":"0.1.9-20261115","channel":"release","buildNumber":9,"setup":"ThixBarSetup.exe","sha256":"AB","packages":{"win-x64":{"file":"ThixBarSetup.exe","sha256":"AB"}}}""";
            var manifest = new HttpResponseMessage { Content = new StringContent(json, Encoding.UTF8, "application/json") }.Content
                .ReadFromJsonAsync<UpdateManifest>().GetAwaiter().GetResult();
            Ensure(manifest is { BuildNumber: 9 } && UpdateService.PackageFor(manifest, "win-x64")?.File == "ThixBarSetup.exe", "manifest not read");
            return Task.FromResult("");
        });

        await Check("MatCloud contract (JSON)", () =>
        {
            var now = DateTimeOffset.UtcNow;
            var item = new SyncItemDto { Collection = "widgets", Key = Guid.NewGuid().ToString("D"), Data = "{\"name\":\"x\"}", UpdatedAt = now, Revision = 3 };
            var json = JsonSerializer.Serialize(new SyncChangeSet([item], 3, false), CloudContract.Json);
            var back = JsonSerializer.Deserialize<SyncChangeSet>(json, CloudContract.Json);
            Ensure(back is { Latest: 3 } && back.Items[0].Key == item.Key, "change set not read back");
            Ensure(CloudApps.Find(CloudApps.Bar)?.Name == "ThixBar", "app id missing in the contract");
            return Task.FromResult("");
        });

        await Check("store (SQLite: widgets, data sources), templates and sample data", () =>
        {
            SampleData.Create();
            Ensure(WidgetService.List().Count == 12 && ConnectionService.List().Count == 4, "samples missing");
            foreach (var template in TemplateService.All.Where(template => template.NeedsConnection is null))
            {
                var widget = WidgetService.Preview(TemplateService.InputFor(template), null);
                Ensure(widget.Name.Length > 0, $"template {template.Id} not usable");
            }

            var stored = BarStore.ReadData(EntityKind.Widget, WidgetService.List()[0].Id) ?? "";
            Ensure(stored.Contains("\"look\"", StringComparison.Ordinal), "widget JSON not written");
            return Task.FromResult($"{WidgetService.List().Count} widgets, {TemplateService.All.Count} templates");
        });

        await Check("values of this computer (only asking)", async () =>
        {
            var parts = new List<string>();
            foreach (var (metric, target) in new[] { (SystemMetric.CpuLoad, ""), (SystemMetric.Memory, ""), (SystemMetric.Network, ""), (SystemMetric.NetworkUp, ""), (SystemMetric.Disk, ""), (SystemMetric.Disk, "*"), (SystemMetric.DiskFree, ""), (SystemMetric.Uptime, "") })
            {
                var widget = WidgetService.Preview(new WidgetInput { Name = "Test", Values = [ThisComputer(metric, target)] }, null);
                var reading = await WidgetEngine.ReadOnceAsync(widget);
                Ensure(reading.Status != WidgetStatus.Error, $"{metric}: {reading.Error}");
                parts.Add($"{metric}{(target.Length > 0 ? " " + target : "")} {reading.Text}");
            }

            var temperature = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput { Name = "Test", Values = [ThisComputer(SystemMetric.CpuTemperature)] }, null));
            parts.Add($"temperature {(temperature.Status == WidgetStatus.Error ? "not offered" : temperature.Text)}");
            return string.Join(", ", parts);
        });

        await Check("sources against answers in memory (Home Assistant, UniFi sign-in, REST + JSON path)", async () =>
        {
            Core.Infrastructure.HttpClients.HandlerForTests = new SampleServer();
            try
            {
                var home = ConnectionService.List().First(connection => connection.Kind == ConnectionKind.HomeAssistant);
                var unifi = ConnectionService.List().First(connection => connection.Kind == ConnectionKind.UniFi);
                var lights = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput
                {
                    Name = "Lichter",
                    Values = [new WidgetValue { Source = WidgetSource.HomeAssistant, HomeAssistant = new() { ConnectionId = home.Id, Mode = HomeAssistantMode.Count, Domain = "light", CountedState = "on" } }],
                }, null));
                Ensure(lights.Value == 2, $"Home Assistant: {lights.Error}{lights.Text}");
                var wan = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput
                {
                    Name = "WAN",
                    Values =
                    [
                        new WidgetValue { Source = WidgetSource.UniFi, UniFi = new() { ConnectionId = unifi.Id, Metric = UniFiMetric.WanThroughput } },
                        new WidgetValue { Source = WidgetSource.UniFi, UniFi = new() { ConnectionId = unifi.Id, Metric = UniFiMetric.WanUpload } },
                    ],
                }, null));
                Ensure(wan.Value is > 99 and < 101, $"UniFi: {wan.Error}{wan.Text}");
                var web = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput
                {
                    Name = "REST", Values = [new WidgetValue { Source = WidgetSource.Web, Web = new() { Url = "https://api.example.com/status", JsonPath = "data.items[1].value" } }],
                }, null));
                Ensure(web.Value == 21.5, $"REST: {web.Error}{web.Text}");
                return $"{lights.Text} · {wan.Text} · {web.Text}";
            }
            finally
            {
                Core.Infrastructure.HttpClients.HandlerForTests = null;
            }
        });

        await Check("FRITZ!Box against answers in memory (UPnP, tr64desc.xml, SOAP, digest, host list)", async () =>
        {
            Core.Infrastructure.HttpClients.HandlerForTests = new SampleFritzBox();
            try
            {
                var box = ConnectionService.List().First(connection => connection.Kind == ConnectionKind.FritzBox);
                WidgetValue Value(FritzBoxMetric metric) => new() { Source = WidgetSource.FritzBox, FritzBox = new() { ConnectionId = box.Id, Metric = metric } };
                var speed = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput { Name = "FRITZ!Box", Values = [Value(FritzBoxMetric.Throughput)] }, null));
                Ensure(speed.Values.Count == 2 && speed.Values[1].Number == 100 && speed.Values[1].Max == 250, $"speed: {speed.Error}{speed.Text}");
                var guest = await WidgetEngine.ReadOnceAsync(WidgetService.Preview(new WidgetInput { Name = "Gäste", Values = [Value(FritzBoxMetric.GuestWifi), Value(FritzBoxMetric.Devices)] }, null));
                Ensure(guest.Values[0].Entities is [{ IsOn: true }] && guest.Values[1].Number == 2, $"guest network and devices: {guest.Error}{guest.Text}");
                var test = await ConnectionService.TestAsync(ConnectionService.ToInput(box), box.Id);
                Ensure(test.Contains("FRITZ!OS 8.02", StringComparison.Ordinal), $"test: {test}");
                return $"{speed.Text} · {guest.Text}";
            }
            finally
            {
                Core.Infrastructure.HttpClients.HandlerForTests = null;
            }
        });

        // a cold Windows PowerShell on a CI runner (virus scanner, first start) may take far longer than on a computer in use: two minutes
        await Check(OperatingSystem.IsWindows() ? "script (Windows PowerShell, JSON output)" : "script (zsh)", async () =>
        {
            var input = OperatingSystem.IsWindows()
                ? new WidgetInput { Name = "Skript", Values = [new WidgetValue { Source = WidgetSource.Script, Script = new() { Shell = ScriptShell.PowerShell, Code = "@{ text = 'läuft'; value = 6 * 7; status = 'ok' } | ConvertTo-Json -Compress", TimeoutSeconds = 120 } }] }
                : new WidgetInput { Name = "Skript", Values = [new WidgetValue { Source = WidgetSource.Script, Script = new() { Shell = ScriptShell.Shell, Code = "echo \"$((6 * 7)) °C\"", TimeoutSeconds = 120 } }] };
            var (reading, _) = await WidgetEngine.TestAsync(input, null);
            Ensure(reading.Status != WidgetStatus.Error && reading.Value == 42, $"script: {reading.Error}{reading.Text}");
            return reading.Text;
        });

        await Check("formats, numbers and paths (regular expressions)", () =>
        {
            Ensure(WidgetFormat.ParseNumber("21,5 °C") == 21.5 && WidgetFormat.ParseNumber("1.234,5") == 1234.5, "numbers");
            Ensure(Core.Infrastructure.SystemStats.ParsePmset("Now drawing from 'AC Power'\n -InternalBattery-0 (id=1)\t85%; charging; 1:23 remaining present: true") is { Percent: 85, Charging: true }, "pmset");
            Ensure(ScriptRunner.ParseOutput("42 %") is { Value: 42, Unit: "%" }, "script output");
            Ensure(JsonPath.IsValid("data.items[0].value") && !JsonPath.IsValid("data..x"), "JSON paths");
            return Task.FromResult("");
        });

        await Check("install options (installer.json, arguments)", () =>
        {
            Ensure(InstallerOptions.Config is { Autostart: not null, DesktopShortcut: not null, AutomaticUpdates: not null }, "installer.json not read");
            var request = InstallerOptions.Parse([InstallerOptions.QuietArgument, "--autostart=no", "--desktop-shortcut=yes"]);
            Ensure(request is { Action: SetupAction.Install, Choices: { Autostart: false, DesktopShortcut: true } }, "arguments not read");
            return Task.FromResult("");
        });

        await Check("token store", () =>
        {
            TokenStore.UseMemoryForTests(false);
            try
            {
                var stored = TokenStore.Save("self-test", "geheim");
                Ensure(TokenStore.Read("self-test", stored) == "geheim", "token not read back");
                TokenStore.Delete("self-test");
            }
            finally
            {
                TokenStore.UseMemoryForTests(true);
            }

            return Task.FromResult("");
        });

        if (OperatingSystem.IsWindows())
        {
            await Check("shortcut (COM)", () =>
            {
                var link = Path.Combine(AppPaths.DataDirectory, "ThixBar.lnk");
                Core.Platform.Windows.ShellLink.Write(link, App.ExecutablePath, AppPaths.DataDirectory, "Selbsttest", App.ExecutablePath);
                Ensure(File.Exists(link) && new FileInfo(link).Length > 0, "no .lnk written");
                return Task.FromResult("");
            });

            await Check("task bar (only asking)", () =>
            {
                var taskbar = Core.Platform.Windows.Taskbar.Find();
                return Task.FromResult(taskbar is null ? "no task bar (no Explorer)" : $"{taskbar.Edge}, {taskbar.Width}×{taskbar.Height}, notification area {(taskbar.NotifyLeft is null ? "not found" : "found")}, light {Core.Platform.Windows.Taskbar.UsesLightTaskbar()}, full screen {Core.Platform.Windows.Taskbar.IsFullScreenAppRunning()}");
            });

            await Check("task bar buttons (UI Automation)", async () =>
            {
                // source-generated COM in the trimmed program: UI Automation is created and – with Explorer – reads Start and the programs
                var items = await Task.Run(Core.Platform.Windows.TaskbarItems.ScanOnce);
                return items is null ? "no task bar (no Explorer)" : $"{items.Count} stretches, {items.Sum(item => item.Width)} px";
            });
        }

        await Check("windows and bindings", async () =>
        {
            SampleData.UseReadings();
            var window = new MainWindow();
            window.ShowFromTray();
            await Settle();
            Ensure(window.WidgetsPage.Table.Items.Count == 12, "widgets not listed");
            window.ShowWidget(WidgetService.List()[0].Id);
            await Settle();
            window.ShowTemplates();
            await Settle();
            Ensure(window.TemplatesPage.Shown.Count > 10, "templates not shown");
            window.ShowConnections();
            await Settle();
            window.ShowBar();
            await Settle();
            window.ShowSettings();
            await Settle();
            window.ShowAbout();
            await Settle();

            var bar = new Bar.BarWindow();
            bar.SetWanted(true);
            await Settle();
            Ensure(bar.Strip.Chips.Count > 0, "the bar shows no widget");
            var widgetWindow = new Bar.WidgetWindow(WidgetService.List().First(widget => widget.TemplateId == "unifi-wan").Id);
            widgetWindow.Show();
            await Settle();
            Ensure(widgetWindow.ValueText.Contains("124,6", StringComparison.Ordinal), $"widget window: {widgetWindow.ValueText}");
            widgetWindow.CloseOnce();
            var menu = new Bar.WidgetMenuWindow(WidgetService.List()[0].Id, () => { });
            menu.Show();
            await Settle();
            menu.CloseOnce();
            bar.Shutdown();

            if (OperatingSystem.IsWindows())
            {
                var setup = Setup.ThixBarSetup.Create(isUninstall: false, InstallService.IsInstalled, InstallService.InstalledVersion, InstallService.ProgramFolder, _ => Task.CompletedTask);
                setup.Show();
                await Settle();
                setup.Close();
            }

            ProblemReports.WriteHang(TimeSpan.FromSeconds(9), withDump: false);
            Dialogs.ProblemReportDialog.ShowUnseen()?.Close();
            window.IsExiting = true;
            window.Close();
            return "";
        });

        await Check("colour picker (its look in the trimmed program)", async () =>
        {
            var choice = new Controls.ColorChoice("Test") { Color = Core.Models.WidgetColor.FromRgb(255, 136, 0) };
            var picker = choice.Picker();
            var window = new Avalonia.Controls.Window { Width = 360, Height = 460, Content = choice.Flyout is Avalonia.Controls.Flyout { Content: Avalonia.Controls.Control content } ? content : picker };
            window.Show();
            await Settle();
            try
            {
                Ensure(Avalonia.VisualTree.VisualExtensions.GetVisualChildren(picker).Any(), "the colour picker has no look");
                Ensure(picker.Color.R == 255 && picker.Color.G == 136, "the colour did not arrive");
                return "";
            }
            finally
            {
                window.Close();
            }
        });

#if WINDOWS
        // the dashboard of Home Assistant: WebView2 (classic COM in the trimmed program) with the start script that signs the page in
        if (OperatingSystem.IsWindows())
        {
            await Check("dashboard browser (WebView2, start script)", async () =>
            {
                var browser = new Browser.WebView2Browser();
                var window = new Avalonia.Controls.Window { Width = 480, Height = 320, Content = browser };
                window.Show();
                await Settle();
                try
                {
                    await browser.StartAsync(new Browser.BrowserOptions(new Uri("data:text/html,<title>ThixBar</title><p>Selbsttest</p>"),
                        Path.Combine(Core.Infrastructure.AppPaths.DataDirectory, "webview-self-test"), "window.thixBar = 1;", ""));
                    var loaded = await browser.FirstPage.WaitAsync(TimeSpan.FromSeconds(30));
                    Ensure(loaded, "the page did not load");
                    return browser.EngineVersion;
                }
                finally
                {
                    window.Close();
                }
            });
        }
#endif

        report.AppendLine(failures == 0 ? "PASSED" : $"FAILED ({failures})");
        await File.WriteAllTextAsync(reportPath, report.ToString(), Encoding.UTF8);

        // The temporary data folder goes again (unless the report was written into it).
        BarStore.Close();
        if (!Path.GetFullPath(reportPath).StartsWith(Path.GetFullPath(AppPaths.DataDirectory), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Directory.Delete(AppPaths.DataDirectory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return failures == 0 ? 0 : 1;
    }

    private static WidgetValue ThisComputer(SystemMetric metric, string target = "") => new() { Source = WidgetSource.System, System = new() { Metric = metric, Target = target } };

    private static void Ensure(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static async Task Settle()
    {
        for (var round = 0; round < 10; round++)
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            await Task.Delay(30);
        }
    }

    /// <summary>
    /// A FRITZ!Box in memory: UPnP IGD (100 Mbit/s down on a line of 250), tr64desc.xml, TR-064 behind digest authentication (MD5, qop=auth), the
    /// device info, the guest network (WLANConfiguration:3, AP type "guest", on) and a host list of three with two online.
    /// </summary>
    private sealed class SampleFritzBox : HttpMessageHandler
    {
        private const string Nonce = "selftest-nonce";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var action = request.Headers.TryGetValues("SOAPACTION", out var actions) ? actions.First().Trim('"').Split('#').Last() : "";
            if (path == "/tr64desc.xml")
            {
                var services = string.Concat(new[] { "DeviceInfo:1", "WLANConfiguration:1", "WLANConfiguration:2", "WLANConfiguration:3", "Hosts:1", "LANConfigSecurity:1" }
                    .Select(service => $"<service><serviceType>urn:dslforum-org:service:{service}</serviceType><controlURL>/upnp/control/{service.Replace(":", "", StringComparison.Ordinal).ToLowerInvariant()}</controlURL></service>"));
                return Xml(HttpStatusCode.OK, $"<?xml version=\"1.0\"?><root xmlns=\"urn:dslforum-org:device-1-0\"><device><friendlyName>FRITZ!Box 7590 AX</friendlyName><serviceList>{services}</serviceList></device></root>");
            }

            if (path.StartsWith("/igdupnp/", StringComparison.Ordinal))
            {
                return Soap(action, action == "GetAddonInfos"
                    ? "<NewByteSendRate>2500000</NewByteSendRate><NewByteReceiveRate>12500000</NewByteReceiveRate>"
                    : "<NewLayer1UpstreamMaxBitRate>40000000</NewLayer1UpstreamMaxBitRate><NewLayer1DownstreamMaxBitRate>250000000</NewLayer1DownstreamMaxBitRate><NewPhysicalLinkStatus>Up</NewPhysicalLinkStatus>");
            }

            if (path == "/devicehostlist.lua")
            {
                return Xml(HttpStatusCode.OK, "<List><Item><Active>1</Active><HostName>anna-pc</HostName><InterfaceType>Ethernet</InterfaceType></Item><Item><Active>1</Active><HostName>handy</HostName><InterfaceType>802.11</InterfaceType></Item><Item><Active>0</Active><HostName>tv</HostName></Item></List>");
            }

            // TR-064: digest with the password of the sample data source
            var authorization = request.Headers.TryGetValues("Authorization", out var values) ? values.First() : "";
            var pairs = Digest.Pairs(authorization.StartsWith("Digest ", StringComparison.Ordinal) ? authorization[7..] : "");
            var ha1 = Digest.Md5($"thixbar:F!Box SOAP-Auth:sample-password");
            var expected = Digest.Md5($"{ha1}:{Nonce}:{pairs.GetValueOrDefault("nc")}:{pairs.GetValueOrDefault("cnonce")}:auth:{Digest.Md5($"POST:{pairs.GetValueOrDefault("uri")}")}");
            if (pairs.GetValueOrDefault("response") != expected)
            {
                var challenge = Xml(HttpStatusCode.Unauthorized, "");
                challenge.Headers.TryAddWithoutValidation("WWW-Authenticate", $"Digest realm=\"F!Box SOAP-Auth\", nonce=\"{Nonce}\", algorithm=MD5, qop=\"auth\"");
                return challenge;
            }

            await Task.CompletedTask;
            return Soap(action, action switch
            {
                "GetInfo" when path.Contains("wlan", StringComparison.Ordinal) => "<NewEnable>1</NewEnable><NewStatus>Up</NewStatus><NewSSID>Gastzugang</NewSSID>",
                "GetInfo" => "<NewModelName>FRITZ!Box 7590 AX</NewModelName><NewSoftwareVersion>154.08.02</NewSoftwareVersion>",
                "X_AVM-DE_GetWLANExtInfo" => path.EndsWith('3') ? "<NewX_AVM-DE_APType>guest</NewX_AVM-DE_APType>" : "<NewX_AVM-DE_APType>normal</NewX_AVM-DE_APType>",
                "X_AVM-DE_GetHostListPath" => "<NewX_AVM-DE_HostListPath>/devicehostlist.lua?sid=1</NewX_AVM-DE_HostListPath>",
                "X_AVM-DE_GetCurrentUser" => "<NewX_AVM-DE_CurrentUserRights>&lt;rights&gt;&lt;path&gt;BoxAdmin&lt;/path&gt;&lt;access&gt;readwrite&lt;/access&gt;&lt;/rights&gt;</NewX_AVM-DE_CurrentUserRights>",
                _ => "",
            });
        }

        private static HttpResponseMessage Soap(string action, string arguments) => Xml(HttpStatusCode.OK,
            $"<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><u:{action}Response xmlns:u=\"urn:x\">{arguments}</u:{action}Response></s:Body></s:Envelope>");

        private static HttpResponseMessage Xml(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "text/xml") };
    }

    /// <summary>Home Assistant, a UniFi console and a REST API in memory: the answers the self test reads.</summary>
    private sealed class SampleServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var (status, body) = path switch
            {
                "/api/states" => (HttpStatusCode.OK, """[{"entity_id":"light.kueche","state":"on","attributes":{"friendly_name":"Küche"}},{"entity_id":"light.flur","state":"on","attributes":{}},{"entity_id":"light.bad","state":"off","attributes":{}}]"""),
                "/api/auth/login" => (HttpStatusCode.OK, "{}"),
                "/proxy/network/api/s/default/stat/health" => (HttpStatusCode.OK, """{"meta":{"rc":"ok"},"data":[{"subsystem":"wan","status":"ok","rx_bytes-r":12500000,"tx_bytes-r":2500000,"wan_ip":"203.0.113.42"},{"subsystem":"www","latency":8,"uptime":3600}]}"""),
                "/status" => (HttpStatusCode.OK, """{"data":{"items":[{"value":1},{"value":21.5}]}}"""),
                _ => (HttpStatusCode.NotFound, "{}"),
            };
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (path == "/api/auth/login")
            {
                response.Headers.Add("Set-Cookie", "TOKEN=selftest; Path=/; Secure; HttpOnly");
                response.Headers.Add("X-CSRF-Token", "csrf");
            }

            return Task.FromResult(response);
        }
    }
}
