# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code: update it whenever architecture, interfaces or conventions change.

## What ThixBar is

**Widgets for the task bar of Windows and the menu bar of macOS** (desktop app with a window and a tray / menu bar icon). A widget is a
**control with its values bound to it**: up to eight **values** (`WidgetValue`), each with its own source – **this computer** (processor load and
temperature, memory, network download and upload, a drive used % / free GB – the system drive, one, or **every drive** (target "*": one value per
drive), battery, uptime), **Home Assistant** (an entity – a light knows its brightness, a thermostat its temperatures and modes –, how many of a
domain are "on", the sum of several, a **room** = area via the template API – the form picks entities and rooms in a **picker** with search, kinds and
rooms –, the **energy dashboard** with nothing to set up: `EnergyDashboard`
reads `energy/get_prefs` and today's statistics over the WebSocket API (`HomeAssistantSocket`: the hours and the power curve of 5 minutes in one call) and the power sensors in one template call, and
works out the flows with Home Assistant's own formulas – the home, the sun, the grid, the battery as values, the whole `EnergyFlow` with them), **UniFi** (WAN download / upload, clients, internet status – UniFi OS
or classic, local account or API key), **FRITZ!Box** (AVM, port 49000 over plain HTTP: the speed of the internet now – download and upload as two
answers of one value, the scale the line –, download, upload, the line, internet status with uptime and external IP, devices online, the **guest
network** that switches; without sign-in through UPnP IGD when the box sends its "Statusinformationen über UPnP", else TR-064 with HTTP digest auth
and a FRITZ!Box user – `FritzBoxClient`), **web / REST** (JSON path or first line; a secret header), **scripts** (PowerShell, pwsh, zsh / cmd: text, a
number with unit, JSON, or several values `{"values": […]}`), **ping**, **clocks** – and its own look (name, icon, format, unit, decimals, colour,
scale, thresholds, the width it keeps, in the bar or only in the window). The widget's **look** (`WidgetLook`) is the control: Text, Stacked
(on top of each other), Graph (area / line / columns, width, points, thickness, shared scale), Bars (one per value), Gauge (rings), Switch (an
entity of Home Assistant or the guest network of a FRITZ!Box), Flow (the energy dashboard: sun → home → grid with running dots; the window draws the flow like Home Assistant and under it the course of today like the monitors of solar systems: "Leistung heute" – the power curve 0–24 h with the battery's charge – or "Energie je Stunde" – stacked bars like Home Assistant's "Energieverbrauch" –, a line and every value under the pointer, and Autarkie, Eigenverbrauch, Ertrag, Bezug, Einspeisung) – the text beside, inside or hidden – with icon, label and **colours of the theme or the person's own** (`WidgetColor`:
theme key or hex, icon, label, text, background, ground). An interval, a **click** (its window, a web address, a script, a program, a service of
Home Assistant, **switch** an entity, open a **dashboard** of Home Assistant in a WebView window signed in with the data source's token, switch the
**guest network of a FRITZ!Box** – over, on or off –, refresh)
and up to six **quick actions** in its **window** (a tile per value, the **controls of Home Assistant**: switch, dim, thermostat − / + and modes,
cover, scene, player – the curves of the last 120 values with legend, the details). Right click: its menu (details, refresh, edit, interval, move,
pause, hide here). Numbers keep their width (the widest of their scale, never narrower while the app runs): neighbours do not jump. **Templates** for everything; **data sources** (Home Assistant,
UniFi, FRITZ!Box, web) hold address and settings; their token / password / API key stays on each computer. **MatCloud** (the cloud of all Thix
apps, sibling repository `../MatCloud`, app id `bar`, contract 1.19.0, the **general sync**, no module of its own) keeps widgets and data sources the
same on every device. UI in **German and English** (MatDesign docs/LANGUAGES.md): the system decides, the setting Sprache/Language (Einstellungen › Allgemein)
overrides it at the next start; code, comments and identifiers English.
The sign-in at MatCloud starts with `https://matcloud.info` (`SyncService.DefaultServerUrl`) while no cloud was used yet; the address used before stays, also after signing out.

Where the widgets sit:
- **Windows:** a tool window that never takes the focus (`BarWindow`), in the task bar on its right (before the notification area) or its left
  (the windows Shell_TrayWnd / TrayNotifyWnd and their screen, kept above the task bar, light/dark like the task bar), or
  floating (bottom right above the task bar, or at the top). In the task bar it **never covers Start, the search, the programs or the widgets of
  Windows**: `TaskbarItems` reads their buttons through UI Automation (a thread of its own, every 3 s and soon after a foreground change; source-
  generated COM, `IUIAutomation`) and `TaskbarSpace` (pure arithmetic, tested) puts the bar into the free place nearest to the side and distance
  the person set – it stays on its side as long as that place shows one widget and "+n"; widgets that do not fit go behind the chip "+n"
  (`BarStrip.Fit`, `MoreWindow`); with no room at all it is not shown (never over the task bar) and comes back by itself when there is room. Dragging the bar with the mouse sets side and
  distance. Every chip of a row is as high as the tallest. **It stays visible:** a guard (120 ms, local window-manager calls only) raises it when
  Explorer put the task bar over it again (after Win+D, a click on the task bar, Start or search closing) and shows it again when the system
  minimized or hid it; it is excluded from Aero Peek and cannot be minimized; every placing is guarded (an exception would stop an Avalonia
  timer for good); `Taskbar.Find` never sends a message to Explorer on the UI thread (a hanging Explorer would freeze the bar). It steps aside
  in full screen on its screen, following the task bar: Windows takes WS_EX_TOPMOST from Shell_TrayWnd while a program is in full screen there, also
  without the focus and for games that keep the style of a title bar (`Taskbar.IsBehindFullScreen`: not topmost and a window above it covers the
  screen). The bar is registered as an app bar without a place (`ABM_NEW`, again after "TaskbarCreated"), so Explorer tells it at once
  (`ABN_FULLSCREENAPP`); the guard looks, too. A window that comes to the front makes the bar be **placed**, never just raised (it would lie on the
  game first). `Taskbar.IsFullScreenAppRunning` adds Direct3D / presentation and a window in front covering the whole screen – not
  the desktop after Win+D, not the shell; `TaskbarSpace.IsFullScreen` is the tested rule –; and with a task bar that hides itself (then only
  floating). No deskband (gone in Windows 11), no injection into Explorer, no SetParent into the task bar.
- **macOS:** one NSStatusItem per widget (`MacStatusItems`, Objective-C runtime: a target class of ThixBar's own receives the clicks), the icon as a
  template image, the text as an attributed title in the widget's colours; or the floating bar.

Stack: **.NET 10**, C#. Desktop: **Avalonia 11.3** with **MatDesktop** (the desktop toolkit of MatDesign: Fluent in the colours of the tokens,
title bar, menu, tray, setup window), SQLite (Microsoft.Data.Sqlite). The app follows MatDesign's rules DESK, TRAY and SETUP. The scaffolding (setup,
updates, autostart, tray, self test, snapshots, CI) comes from ThixFlash / ThixDock.

## Build / run / test

- `dotnet build ThixBar.slnx` – expected: 0 warnings, 0 errors. On Windows the projects target `net10.0-windows10.0.19041.0`, elsewhere
  `net10.0` (`DesktopTargetFramework` in `Directory.Build.props`).
- `dotnet test tests/ThixBar.Tests` – **never a real service, script or program**: `TestData` answers every web address with `FakeServer` (Home
  Assistant http://ha.test:8123, a UniFi OS console https://unifi.test with sign-in, cookie and CSRF token or API key, a FRITZ!Box http://fritz.test:49000 –
  UPnP IGD that can be off, tr64desc.xml, TR-064 behind digest auth whose nonce changes with every challenge and can go stale, the online monitor,
  the host list, two to four WLANs with the guest network that SetEnable switches, the right "FRITZ!Box Einstellungen" or not –, a box that is not
  reachable http://offline.test, a REST API https://api.test),
  every program with `ProcessRunner.ForTests`, the values of the computer with `SystemStatsFake`, pings with `WidgetSources.PingForTests`, every
  address or program the system would open with `FileSystemActions.ForTests`. `CoreTests` (rules of widgets, values and data sources, order, hide, trust,
  templates, readings of several values with colours, thresholds and widths, colours of the theme and own, the upgrade of 0.1 widgets, numbers,
  JSON paths, the free places of the task bar and where the bar goes, script output with several values, every source – several values sharing one request, every drive, a room –, the controls and the
  dashboard of Home Assistant, the FRITZ!Box (SOAP envelopes and answers, faults, tr64desc.xml, the host list, rights, FRITZ!OS, digest auth as RFC 2617
  says, the speed by UPnP with every value of a widget sharing one request, without UPnP the online monitor, no user: what to switch on, a stale nonce,
  a wrong password, the guest network found – marked "guest", the last of three or four – and switched with every check, the test of the data source),
  the catalog of the entity picker (rooms by one template, kinds and counts, domains and states, words in any order, no rooms without the
  template API), the energy dashboard (prefs of every version, flows, now and today, the power curve and the hours of today with missing / null values and times as numbers or text, the key figures), actions, policies, settings, pmset, the engine with a curve per value),
  `SyncTests` (two computers against `FakeCloud`: widgets with their values, looks and own colours and data sources shared – a FRITZ!Box with its
  user; tokens, passwords, secret headers, trust and hidden widgets never),
  `UiTests` (a widget from a template with its live preview, every template saved through the form, the cards of the values with their fields, errors and order, the controls and
  colours of the look (bars, rings, curve, the colour picker), the entity picker (search, kinds, room, keys, double click, several for a sum as chips, a room
  from its cards, without rooms) and the choices of the form (attributes, domains, states), a script tested and allowed, a data source made and tested – a
  FRITZ!Box with its user and the words where the box keeps its users –, the fields of a FRITZ!Box value and its guest network switching in the bar
  and the window (the refusal of the box in words), the window and menu of a widget, the window of a room switching, dimming and setting the thermostat, the energy flow in the bar and its window with the course of today (both views, the pointer, the key figures), the bar with every control, one height, the width numbers keep and its clicks, too little room ("+n" and its window), the page Darstellung with the place, every page light/dark with the keys, snapshot, word mark,
  version, tray, colours, the copies) and `PlatformTests` (setup, autostart, updates). `THIXBAR_SCREENSHOTS=<folder>` keeps the screenshots.
- **UI tests** (`[AvaloniaFact]`) run on the UI thread, so the app goes on only when the test lets it: through `Settle`, `WaitUntil` and `RunFor` of `UiLoop`
  (`using static ThixBar.Tests.UiLoop;`), never through a pump of their own. `Dispatcher.RunJobs` looks at the timers only after a job it ran: in a window at
  rest no `DispatcherTimer` fired. `TestData` begins and ends every test: it waits until the app of the UI test before is gone, and closes the windows a test
  left (`UiTestApp`; `UiTestAppTests` holds both). Every step that runs tests has `timeout-minutes` and `--blame-hang-timeout` (`WorkflowTests`): a test that
  hangs is named and ends the job.
- **Snapshots:** `dotnet run --project src/ThixBar -- --snapshot docs/images [--language en]` draws every window headless (light, dark, 1x, natural size) with
  `SampleData` (data sources Zuhause, UDM Pro, Status-API, FRITZ!Box 7590 AX; widgets CPU (curve), Arbeitsspeicher (bar), UniFi WAN-Bandbreite (up/down on top of each
  other), Laufwerke (every drive), Build-Status, Licht Wohnzimmer (switch), Wohnzimmer (room), Energie (the energy flow), Thermostat, New York
  (paused), FRITZ!Box Internet (up/down beside their curve), Gästenetz (switch), with readings, entities and curves, the catalog of the picker – six rooms, 36 entities, `SampleData.Catalog` – no source asked) and pinned clock 30.11.2026 14:32, version 1.0.0, computer ANNA-PC: `setup-*`,
  `main-{widgets,widget,widget-values,widget-entity,entity-picker,widget-look,widget-script,templates,connections,connection,connection-fritz,bar,settings,cloud,cloud-code,about,folded}`
  (`connection-fritz`: the FRITZ!Box with its user and what "Verbindung testen" says of a 7590 AX – the words are set, no box is asked),
  `bar-preview`, `widget-window`, `widget-fritz` (the speed of the FRITZ!Box), `widget-room`, `widget-energy` (the power curve of a sunny day with battery), `widget-energy-hours` (the same window with the hours), `widget-menu`, `toast`, `tray-icon-{windows,macos}`. A new page: add it to `Snapshot.cs` – and look at the
  pictures. (The exe is a WinExe: its output shows only when redirected to a file.)
- `ThixBar.exe --self-test <report>` checks the published (trimmed) program: JSON, SQLite, templates, the values of this computer (asking only), the
  sources against answers in memory (HttpClient, cookies, JSON; a FRITZ!Box: UPnP, tr64desc.xml, SOAP with XDocument, digest auth, the host list), a real PowerShell script (zsh on macOS), the regular expressions, the token store,
  COM shortcut, the task bar, every window (main window, bar, widget window and menu), on Windows WebView2 with a start script (the dashboard). CI runs it.
- **The MatCloud contract** (`src/ThixBar.Core/MatCloud/`) is a COPY: never edit it here. Change it in MatCloud and copy it again with
  `node ../MatCloud/tools/contract-copy.js src/ThixBar.Core`; `UiTests.The_copy_of_the_MatCloud_contract_is_unchanged` holds it. ThixBar was
  registered with contract 1.19.0 (app id `bar`).
- **MatDesktop** (`src/ThixBar/MatDesktop/`) is a COPY from MatDesign (0.6.8): never edit it here; `UiTests.The_copy_of_MatDesktop_is_unchanged`.
  The menu of the program on macOS is MatDesktop's (`MatAppMenu.Install` in `App.Initialize`; no `UseMatAppMenu()`: the program's own
  `MacOSPlatformOptions` set `DisableDefaultApplicationMenuItems`, which the menu reads): "Über ThixBar" opens the main window on About, "Einstellungen …" (⌘,) on the settings, "ThixBar beenden" (⌘Q) ends it like the tray's "Beenden".
  The widget icons the sprite lacks (cpu, thermometer, memory, battery, zap, lightbulb, wifi …) are ThixBar's own (`Bar/WidgetIcons.cs`, installed
  as resources `MatIcon.<name>`): content of the widgets, not chrome.
- **Texts: German and English.** Every text a person reads is a pair, German first: `T("Speichern", "Save")` / `F("{0} Widgets", "{0} widgets", n)` in `src/ThixBar`
  (global static using of `MatDesktop.MatLanguage`; `MatLanguage.T` in a generic class with a type parameter `T`), the same in `src/ThixBar.Core` (`CoreLanguage`),
  `{mat:T Speichern, Save}` in AXAML; `Texts.Count(n, "Vorlage", "template", "Vorlagen", "templates")`. `App.ApplyLanguage` (in `App.Initialize`, from `AppSettings.Language`;
  `App.LanguageForTests` first) sets the cultures of the process; `Program.Main` starts with `MatRestart.WaitForPrevious`. Numbers and dates a person reads use
  `WidgetFormat.Culture` (the culture of the language in force, de-DE formats on a German system) and the culture's patterns (`d`, `g`, `D`, `t`). Templates
  (`TemplateService.All`, cached per language) and the sample data follow the language; a widget made from a template keeps the words it was made with. Data stays
  as it is: what the person named (widgets, values, data sources, formats, scripts – also the scripts of the templates), what Home Assistant, UniFi and the FRITZ!Box
  answer (entity and room names, faults), log lines and problem reports. `EnergyChart` colours the hover lines of `EnergyDashboard` by their words (both languages):
  change them together. Never change the German text of a pair without the tests (they read German: `GermanTexts` pins the language and de-DE formats;
  `THIXBAR_TEST_SYSTEM_CULTURE=en-US` plays an English CI runner – run the tests once with it before a push); `LanguageTests` opens every page, tab and form,
  the form of every sample widget and template, every data source, the window and menu of every widget, the entity picker and the tray menu in English and fails
  for a German word. Snapshots: `--language en` draws them in English (German without it); the self test runs in German.
- Icons: `cd tools && npm install && node render-icons.js` renders `branding/*.svg` into `branding/png` and `src/ThixBar/Assets`
  (see branding/README.md). The logo is also in MatCloud (`src/MatCloud/wwwroot/img/apps/thixbar*`).
- `THIXBAR_DATA_DIR=<folder>` runs an own instance with its own data.
- `scripts/package-macos.sh` builds `ThixBar.app` (Dock icon, usage descriptions, ad-hoc signature), the update zip and the dmg. Whether the app
  shows in the Dock is not in Info.plist: "Anwendung ins Tray minimieren" decides at run time (`TrayBehavior`).
- **Linux** (x86-64): `scripts/package-linux.sh` builds `ThixBar-linux-x64.tar.gz` with its `install.sh` (no root, `~/.local/opt/ThixBar`; the
  app's own values in `scripts/linux-app.conf`), `scripts/smoke-linux.sh` installs and starts it on an empty desktop in the CI job `linux`. No
  program may put widgets into the panel of a Linux desktop: they float at the top of the screen. The values come from `LinuxStats` (/proc,
  /sys), web widgets run in `Browser/LinuxBrowser`. The three scripts and `LinuxApp.cs`, `LinuxWebView.cs` are COPIES from MatLauncher
  (`tools/linux`; package, places and limits: its docs/LINUX.md): never edit them here, change them there and run `node tools/linux/copy.mjs
  ../ThixBar`.

## Map

```
src/ThixBar.Core       (no UI) models, business layer (static classes), infrastructure, native code
  MatCloud/            COPY of MatCloud's contract 1.19.0 (CloudApps.Bar, the general sync SyncContract, MatCloudClient, sign-in DTOs, CloudHandoff)
  Models/              BarEntity (+ Widget with Values, WidgetInput, Connection, ConnectionInput), Widgets (WidgetSource and the options of each source –
                       FritzBoxMetric –, WidgetValue + ValueLook, WidgetLook (WidgetVisual, GraphStyle, TextPlacement), WidgetAction, WidgetStatus,
                       EntityState (also the guest network of a FRITZ!Box: FritzBoxGuestId, domain "fritzbox"),
                       ValueReading, WidgetReading + ReadingSegment/ReadingDetail, the picker's HomeAssistantCatalog – EntityChoice (state, unit, room,
                       attributes), RoomChoice, EntityGroup, EntityType, DomainChoice, StateChoice –, WidgetTemplate, BarPlacement, WidgetStyle), WidgetColor
                       (theme key or hex, JSON also the numbers of 0.1), Energy (EnergyFlow, EnergyFigures, EnergyDevice, EnergyDay with EnergyPoint (5 minutes) and EnergyHour: the energy dashboard now and today),
                       AppSettings (+ CloudSettings: the bar, HiddenWidgets, TrustedScripts, secrets, the main window
                       WindowX / WindowY / WindowWidth / WindowHeight / WindowMode – MatDesktop's MatWindowPlacement, only SettingsService.Remember writes it),
                       BusinessException
  Business/            WidgetService (CRUD, order, duplicate, pause, hide here, Preview = checked but unsaved, all rules per value – errors name
                       "Value{n}.{Field}" –, UsesConnection, HomeAssistantOf), EnergyDashboard (the energy dashboard of Home Assistant: prefs,
                       sensors, statistics – the hours and the power curve of today –, flows, key figures, the words of the chart – kept 10 / 5 minutes), HomeAssistantSocket (the WebSocket API: commands, frames, errors; ForTests),
                       HomeAssistantEntities (entities from states, switch / dim / thermostat /
                       cover / scene / player, the form's catalog – CatalogAsync: the states and ONE template for every room with its entities
                       (area_entities includes device entities), kept a minute per data source, "Neu laden"; without the template API (admin token
                       only) no rooms and RoomsProblem says why –, KindOf/KindCounts, Matches (words in any order, umlauts either way), Filter, Group
                       (by room, "Ohne Raum" last), Domains, States, StateText, RoomSummary; the dashboard address and its sign-in script), ConnectionService
                       (CRUD, secret in SecretService, TestAsync, refuses delete while used), TemplateService (the templates, InputFor), ScriptTrust
                       (widget id + SHA-256 of the code, trusted when written here, else "Skript erlauben"), WidgetEngine (one loop per shown widget,
                       readings, curves of 120 points, Start/Stop/SetPaused/RefreshAsync, ReadOnceAsync, TestAsync for the form, events
                       ReadingChanged/WidgetsChanged/PausedChanged; HistoryPoint holds a number per value), WidgetSources (every value of a widget at
                       once, a ReadContext shares what they fetch: states, health, a web answer, a script run; system, Home Assistant with rooms via
                       /api/template, UniFi, FRITZ!Box – speed, line, internet, hosts, guest network each fetched once –, web, ping, clock; a value
                       that fails carries its reason), FritzBoxClient (+ FritzBoxSession: digest challenge and count, the services of tr64desc.xml,
                       the guest WLAN, UPnP off for five minutes; Soap: envelopes, answers, faults – 606 a missing right –; Digest: RFC 2617 / 7616
                       MD5 with qop=auth; the guest network: of the WLANConfiguration services from the highest down the one X_AVM-DE_GetWLANExtInfo
                       calls "guest", else the last of three or more; TR-064 one request at a time per box), FritzBoxActions (switch the guest
                       network: policy, data source, user and password, the refusal of the box in words), ScriptRunner
                       (interpreters, temp file, UTF-8, output parsing incl. "values"), SourceClients (HomeAssistantClient with services and templates,
                       UniFiSession + UniFiClient, WebClient, SourceHttp: readable errors, 2 MB – states 16 MB), WidgetFormat (SourceValue, ValueResult,
                       Compose/Failed/Paused, a ValueReading per value with scale and widest text, DisplayColor/SeriesColors, thresholds, numbers in
                       German), JsonPath,
                       ActionService (click and quick actions, every check; the guest network through FritzBoxActions), SampleData, DataEvents, BarSyncItems, SyncService, SettingsService,
                       SecretService, AccessPolicy (LockConfiguration, DisableCloud, DisableUpdates, DisableScripts, DisableNetwork), AutostartService,
                       InstallService, InstallerOptions, UpdateService, MacAppBundle
  Infrastructure/      SystemStats (GetSystemTimes, PDH thermal zones, GlobalMemoryStatusEx, GetSystemPowerStatus; Mach host statistics, sysctl,
                       pmset; NetworkInterface – one measurement shared for a second –, DriveInfo, Drives), HttpClients (shared / with cookies;
                       HandlerForTests), BarStore (SQLite bar.db: Connection, Widget), WidgetUpgrade (a widget of 0.1 – one source – becomes values on
                       every read from the store or the cloud), ProcessRunner, SettingsStore, TokenStore (DPAPI / Keychain), CloudClient, AppPaths, AppInfo, AppClock, Log, ProblemReports
  Platform/            FileSystemActions (open, start), WindowActivation, Windows/Taskbar (position, notification area, auto hide, full screen, light task
                       bar, tool window, keep on top, foreground hook), Windows/TaskbarItems (the buttons of the task bar via UI Automation),
                       Windows/TaskbarSpace (free places, where the bar goes, the side of a drop), Windows/ShellLink, Mac/ObjC, Mac/MacStatusItems
                       (NSStatusItem per widget)
src/ThixBar            (Avalonia app)
  App / Program        start-up, setup mode, single instance, tray, sync, the engine and the bar host, a notification when a widget turns red
  TrayBehavior         "Anwendung ins Tray minimieren" (AppSettings.MinimizeToTray, installer.json `minimizeToTray` – on by default –,
                       `--minimize-to-tray=yes|no`, Einstellungen › Allgemein): on – the tray icon, the X hides the window, a start in the
                       background stays hidden, macOS: in the Dock only while the window is open (NSApplication activation policy, objc) –; off –
                       no tray icon, closing ends ThixBar (MainWindow.ExitRequested → App.ExitApplication), every start shows the window, an
                       ordinary Dock app; ApplyTrayIcon on SettingsService.Changed. The same option in every Thix app (MatLauncher asks it).
  MainWindow           starts where it was (MatWindow.RestorePlacement: off the screens connected now centred in its default size, maximised
                       or full screen again on the screen where it was – else the primary one – with normal bounds that fit; PlacementChanged →
                       SettingsService.Remember); MatTitleBar (in the middle "n Widgets aktiv" = pause / resume), MatNav: Widgets, Vorlagen, Datenquellen, Darstellung, Einstellungen;
                       foot: cloud state, version = About; IBarPage.Refresh (F5); Ctrl/Cmd+1…4, +N new widget, +, settings, +B fold
  Bar/                 BarHost (Windows: BarWindow; macOS: MenuBarHost or the floating BarWindow; clicks, one popup at a time, the dashboard window),
                       BarWindow (place, fit, drag), MenuBarHost (a text widget as attributed title, the others as a picture of the chip), BarStrip (a row
                       of chips of one height, live; Fit: the first that fit and "+n" – MoreChip), MoreWindow (the widgets behind "+n"),
                       WidgetChip (ONE code base for the bar, previews, the menu bar picture and the list: every visual, widths kept), ValueVisuals
                       (ValueScale, ValueBars, ValueGauge, SwitchPill), EnergyVisuals (FlowClock, FlowDots in the bar, EnergyFlowView in the window), EnergyChart (EnergyDayView + EnergyDayChart: the course of today under the flow – power curve or hours, pointer, key figures; it replaces the curve of the last readings there), HistoryChart (curves per value: area / line / columns, compact and chart),
                       BarPopup (no higher than the screen: its content scrolls; + WidgetWindow: tiles per value, EntityRow controls, chart with legend; WidgetMenuWindow: its menu), EntityControls
                       (EntityRow: ONE code base per entity – switch, dimmer, thermostat, cover, scene, player, sensor, the guest network of a
                       FRITZ!Box), DashboardWindow (WebView of a
                       dashboard), BarPreview (Windows task bar + macOS menu bar), WidgetPalette (WidgetColor → tokens / data palette light and dark,
                       or the picked colour), WidgetIcons
  Browser/             IBrowser + Browsers (the engine of this platform), WebView2Browser (Windows; package Microsoft.Web.WebView2, core only,
                       BuiltInComInteropSupport), WebKitBrowser (macOS, WKWebView through the Objective-C runtime, a user script) – from ThixGate
  Pages/               WidgetsPage (+ WidgetForm: Allgemein | Werte | Darstellung | Aktionen, live preview – values of this computer every 2 s –,
                       Jetzt testen, Skript erlauben; ValueEditor: ONE code base per value, a card that folds, up / down / remove; Home Assistant:
                       the entity as a row – icon, name, id, state, room – under its id field (typing still works) with "Auswählen …", a sum as
                       removable chips ("Als Text bearbeiten" shows the lines), Count: the domains present with their counts and the states seen,
                       State: the attributes with their values, Area: the room as a card with "Auswählen …"; the catalog loads when the fields show),
                       TemplatesPage (tiles, Anlegen, Leeres Widget), ConnectionsPage (+ ConnectionForm: Verbindung | Anmeldung – a FRITZ!Box: an
                       optional user, where the box keeps its users and which right switches the guest network –, Verbindung testen),
                       BarPage (Darstellung: live preview – Start, programs and the widgets on their side – and the settings of the bar: the place as four choices, the distance), SettingsPage (Allgemein | Cloud | Updates | Erweitert), AboutPage
  Controls/            WidgetEditors (IconChoice, ColorChoice – theme swatches + "Eigene Farbe" with Avalonia's ColorView –, ActionEditor – one code
                       base for click and quick actions), EntityViews (an entity / a room of Home Assistant as a row, a chip – the form and the picker),
                       ListToolbar, DataTable (+ Pager),
                       PageLayout + FormFields, ActionBar, IconLabel, InfoBar, FormErrors, StatTile, TilePanel, ChartPaint, DataColors
  Tray/ Setup/ Dialogs/  TrayIcon (the widgets with their values, Widgets anzeigen/ausblenden, Alle aktualisieren, Pausieren, Neues Widget), ThixBarSetup,
                       ConfirmDialog, ProblemReportDialog, EntityPickerDialog (the entities / rooms of Home Assistant: search, chips by kind with
                       counts, a room, grouped by room, live state, Neu laden; arrows, Enter, Esc, double click; ticks for a sum, cards for rooms)
  Texts                the words of the model values (German and English), Texts.Count
tests/ThixBar.Tests    CoreTests, SyncTests, UiTests, PlatformTests, LanguageTests (English), GermanTexts; TestData (+ FakeServer), FakeCloud = MatCloud's general sync in memory
```

## Conventions

- **Microsoft C# coding conventions**, file-scoped namespaces, `_camelCase` fields, human-readable names, early returns, little nesting.
- **Business layer = static classes.** UI never touches BarStore, HTTP, a process, files or the registry; validation **and permission checks**
  (AccessPolicy, ScriptTrust) live in the business layer. Errors are `BusinessException(message, field)`; forms show them at the `MatFormField`
  whose `FormErrors.Field` is that field (`PageLayout.ShowError` also switches to its tab). A source that fails is a `SourceException` and becomes a
  reading with status Error (a dash in the bar, the reason in the tooltip and the window) – never a crash.
- **Scripts and programs run only where they are trusted:** a widget's code travels with the cloud to every device; `ScriptTrust` lets it run where
  it was written, or after "Skript erlauben" on that computer; a changed script is untrusted again. `DisableScripts` forbids all. The form's "Jetzt
  testen" runs the code being written (`codeWrittenHere`). Web actions open only http(s).
- **Never log tokens, passwords, API keys or secret headers.** Secrets live in SecretService (DPAPI / Keychain), never in a record or the cloud.
- **Relational rules** (SQLite): PascalCase tables/columns, key `Id` (64 bit), `CreateDate`, `CreateUserId`, `UpdateDate`, `UpdateUserId`,
  `UpdateState` (0 deleted, 1 created, 2 updated); `SyncId` is the GUID in the cloud; tombstones until the cloud has them.
- **Sync rules:** general sync of MatCloud, app `bar`; collections `connections` (first) and `widgets`; last writer wins by UpdatedAt; deletes leave a
  tombstone. What a computer hides (`AppSettings.HiddenWidgets`) and trusts (`TrustedScripts`) stays on it.
- **UI rules:** toolbar above lists (search, filter, sort) – `ListToolbar`; tables with `DataTable`; actions below, left-aligned, positive to negative,
  delete with a gap (`PageLayout.Delete()`); a list page and one create/update page with delete; tabs for areas of one item; hide what does not
  apply (the fields of the chosen source and kind of each value, the settings of the chosen control, the header value only with a header, the
  console fields only for UniFi, the words about FRITZ!Box users only for a FRITZ!Box, the place only on Windows, the menu bar only on macOS); cards keep their distance; About from the version bottom
  left; no command palette. **Chrome colours only from MatDesktop's theme** (`Mat.*` resources, `Themed(...)`, `MatTheme.ColorOf`); widget
  colours are `WidgetColor` values: a key of the theme mapped by `WidgetPalette` onto tokens and the data palette (light and dark), or a colour
  the person picked (data, not code); the one value ThixBar gives is its accent `#793393`.
  `UiTests.No_window_writes_a_colour_of_its_own` holds it. Several instances of a page must work.
- **Platforms:** one code base; differences behind `OperatingSystem.IsWindows()/IsMacOS()`. macOS cannot be checked from Windows: CI builds and tests
  it, the owner tries the menu bar on a Mac. The task bar placement is checked by the owner on Windows 10 and 11 (CI has no Explorer shell).
- Edit text files with the editor tools (UTF-8): Windows PowerShell 5.1 `Get-Content`/`Set-Content` double-encode umlauts.

## Versioning, branches, CI

- `Directory.Build.props` holds major/minor. CI sets `Channel`, `BuildNumber` (GitHub run number), `BuildDate`: release
  `0.1.42-20261203` (main), nightly `nightly-43-20261203` (dev), local `local-20261203` (everything else).
- Branches: `main` = release, `dev` = nightly. **Commits are authored by Matthias Schmoldt only – no co-author trailers, no other
  names, no "generated with" lines.**
- `.github/workflows/desktop.yml`: Windows (test, publish win-x64 single file = `ThixBarSetup.exe`, self test), macOS (test, publish
  osx-arm64 + osx-x64, `package-macos.sh` → dmg/zip), Linux (test, publish linux-x64, `package-linux.sh` → tar.gz, `smoke-linux.sh`), publish (manifest `thixbar-update.json` with `installer`, rolling releases
  `release-channel` / `nightly-channel`, versioned release `v<version>` on main). GitHub Actions must be enabled for the repository
  (Settings › Actions › General) before the first push builds anything; `gh workflow run desktop.yml --ref dev` works before that.
- MatCloud knows the app id `bar` since contract 1.19.0. MatLauncher lists ThixBar in its catalog (`AppCatalog`, app id `thixbar`).
