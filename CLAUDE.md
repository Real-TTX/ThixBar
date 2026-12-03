# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code: update it whenever architecture, interfaces or conventions change.

## What ThixBar is

**Widgets for the task bar of Windows and the menu bar of macOS** (desktop app with a window and a tray / menu bar icon): values in the bar –
**this computer** (processor load and temperature, memory, network down/up, disks, battery, uptime), **Home Assistant** (the state of an entity,
how many of a domain are "on", the sum of several), **UniFi** (WAN throughput, clients, internet status with latency – UniFi OS or the classic
Network application, local account or API key), **web services / REST APIs** (a value by JSON path, or the first line of text; a secret header),
**scripts** (PowerShell, PowerShell 7, zsh / cmd: text, a number with its unit, or JSON with text, value, status, icon, colour, tooltip, details),
**ping** and **clocks** of other time zones. Each widget has a look (icon, label, format with placeholders and colour groups, colours from the theme,
thresholds amber/red, a sparkline, compact), an interval, a **click** (its window, a web address, a script, a program, a service of Home Assistant,
refresh) and up to six **quick actions** in its **window** (values in big tiles, the curve of the last 120 values, the details of the source).
Right click: its menu (details, refresh, edit, interval, move, pause, hide here). **Templates** for everything; **data sources** (Home Assistant,
UniFi, web) hold address and settings; their token / password / API key stays on each computer. **ThixCloud** (MatCloud, the cloud of all Thix
apps, sibling repository `../MatCloud`, app id `bar`, contract 1.19.0, the **general sync**, no module of its own) keeps widgets and data sources the
same on every device. UI language German; code, comments and identifiers English.

Where the widgets sit:
- **Windows:** a tool window that never takes the focus (`BarWindow`), in the task bar left of the notification area or at its left end (Shell_TrayWnd
  / TrayNotifyWnd via SHAppBarMessage, kept above the task bar after every foreground change, light/dark like the task bar), or floating (bottom right
  above the task bar, or at the top). It steps aside in full screen (SHQueryUserNotificationState) and with a task bar that hides itself (then only
  floating). No deskband (gone in Windows 11), no injection into Explorer.
- **macOS:** one NSStatusItem per widget (`MacStatusItems`, Objective-C runtime: a target class of ThixBar's own receives the clicks), the icon as a
  template image, the text as an attributed title in the widget's colours; or the floating bar.

Stack: **.NET 10**, C#. Desktop: **Avalonia 11.3** with **MatDesktop** (the desktop toolkit of MatDesign: Fluent in the colours of the tokens,
title bar, menu, tray, setup window), SQLite (Microsoft.Data.Sqlite). The app follows MatDesign's rules DESK, TRAY and SETUP. The scaffolding (setup,
updates, autostart, tray, self test, snapshots, CI) comes from ThixFlash / ThixDock.

## Build / run / test

- `dotnet build ThixBar.slnx` – expected: 0 warnings, 0 errors. On Windows the projects target `net10.0-windows10.0.19041.0`, elsewhere
  `net10.0` (`DesktopTargetFramework` in `Directory.Build.props`).
- `dotnet test tests/ThixBar.Tests` – **never a real service, script or program**: `TestData` answers every web address with `FakeServer` (Home
  Assistant http://ha.test:8123, a UniFi OS console https://unifi.test with sign-in, cookie and CSRF token or API key, a REST API https://api.test),
  every program with `ProcessRunner.ForTests`, the values of the computer with `SystemStatsFake`, pings with `WidgetSources.PingForTests`, every
  address or program the system would open with `FileSystemActions.ForTests`. `CoreTests` (rules of widgets and data sources, order, hide, trust,
  templates, format and colour groups, thresholds, numbers, JSON paths, script output, every source, actions, policies, settings, pmset, the engine),
  `SyncTests` (two computers against `FakeCloud`: widgets and data sources shared; tokens, secret headers, trust and hidden widgets never),
  `UiTests` (a widget from a template with its live preview, the fields of each source, a script tested and allowed, a data source made and tested,
  the window and menu of a widget, the bar and its clicks, the page Darstellung, every page light/dark with the keys, snapshot, word mark,
  version, tray, colours, the copies) and `PlatformTests` (setup, autostart, updates). `THIXBAR_SCREENSHOTS=<folder>` keeps the screenshots.
- **Snapshots:** `dotnet run --project src/ThixBar -- --snapshot docs/images` draws every window headless (light, dark, 1x, natural size) with
  `SampleData` (data sources Zuhause, UDM Pro, Status-API; widgets CPU-Temperatur, Arbeitsspeicher, UniFi WAN-Bandbreite, Build-Status, Home
  Assistant Lichter / Energie, New York (paused), with readings and curves – no source asked) and pinned clock 30.11.2026 14:32, version 1.0.0,
  computer ANNA-PC: `setup-*`, `main-{widgets,widget,widget-look,widget-script,templates,connections,connection,bar,settings,cloud,cloud-code,about,
  folded}`, `bar-preview`, `widget-window`, `widget-menu`, `toast`, `tray-icon-{windows,macos}`. A new page: add it to `Snapshot.cs` – and look at the
  pictures. (The exe is a WinExe: its output shows only when redirected to a file.)
- `ThixBar.exe --self-test <report>` checks the published (trimmed) program: JSON, SQLite, templates, the values of this computer (asking only), the
  sources against answers in memory (HttpClient, cookies, JSON), a real PowerShell script (zsh on macOS), the regular expressions, the token store,
  COM shortcut, the task bar, every window (main window, bar, widget window and menu). CI runs it.
- **The MatCloud contract** (`src/ThixBar.Core/MatCloud/`) is a COPY: never edit it here. Change it in MatCloud and copy it again with
  `node ../MatCloud/tools/contract-copy.js src/ThixBar.Core`; `UiTests.The_copy_of_the_MatCloud_contract_is_unchanged` holds it. ThixBar was
  registered with contract 1.19.0 (app id `bar`).
- **MatDesktop** (`src/ThixBar/MatDesktop/`) is a COPY from MatDesign (0.2.0): never edit it here; `UiTests.The_copy_of_MatDesktop_is_unchanged`.
  The widget icons the sprite lacks (cpu, thermometer, memory, battery, zap, lightbulb, wifi …) are ThixBar's own (`Bar/WidgetIcons.cs`, installed
  as resources `MatIcon.<name>`): content of the widgets, not chrome.
- Icons: `cd tools && npm install && node render-icons.js` renders `branding/*.svg` into `branding/png` and `src/ThixBar/Assets`
  (see branding/README.md). The logo is also in MatCloud (`src/MatCloud/wwwroot/img/apps/thixbar*`).
- `THIXBAR_DATA_DIR=<folder>` runs an own instance with its own data.
- `scripts/package-macos.sh` builds `ThixBar.app` (Dock icon, usage descriptions, ad-hoc signature), the update zip and the dmg.

## Map

```
src/ThixBar.Core       (no UI) models, business layer (static classes), infrastructure, native code
  MatCloud/            COPY of MatCloud's contract 1.19.0 (CloudApps.Bar, the general sync SyncContract, MatCloudClient, sign-in DTOs, CloudHandoff)
  Models/              BarEntity (+ Widget, WidgetInput, Connection, ConnectionInput), Widgets (WidgetSource and the options of each source, WidgetLook,
                       WidgetAction, WidgetColor, WidgetStatus, WidgetReading + ReadingSegment/ReadingDetail, WidgetTemplate, BarPlacement, WidgetStyle),
                       AppSettings (+ CloudSettings: the bar, HiddenWidgets, TrustedScripts, secrets), BusinessException
  Business/            WidgetService (CRUD, order, duplicate, pause, hide here, Preview = checked but unsaved, all rules per source), ConnectionService
                       (CRUD, secret in SecretService, TestAsync, refuses delete while used), TemplateService (the templates, InputFor), ScriptTrust
                       (widget id + SHA-256 of the code, trusted when written here, else "Skript erlauben"), WidgetEngine (one loop per shown widget,
                       readings, curves of 120 points, Start/Stop/SetPaused/RefreshAsync, ReadOnceAsync, TestAsync for the form, events
                       ReadingChanged/WidgetsChanged/PausedChanged), WidgetSources (system, Home Assistant, UniFi, web, ping, clock), ScriptRunner
                       (interpreters, temp file, UTF-8, output parsing), SourceClients (HomeAssistantClient, UniFiSession + UniFiClient, WebClient,
                       SourceHttp: readable errors, 2 MB), WidgetFormat (Compose/Failed/Paused, groups "|", thresholds, numbers in German), JsonPath,
                       ActionService (click and quick actions, every check), SampleData, DataEvents, BarSyncItems, SyncService, SettingsService,
                       SecretService, AccessPolicy (LockConfiguration, DisableCloud, DisableUpdates, DisableScripts, DisableNetwork), AutostartService,
                       InstallService, InstallerOptions, UpdateService, MacAppBundle
  Infrastructure/      SystemStats (GetSystemTimes, PDH thermal zones, GlobalMemoryStatusEx, GetSystemPowerStatus; Mach host statistics, sysctl,
                       pmset; NetworkInterface, DriveInfo), HttpClients (shared / with cookies; HandlerForTests), BarStore (SQLite bar.db: Connection,
                       Widget), ProcessRunner, SettingsStore, TokenStore (DPAPI / Keychain), CloudClient, AppPaths, AppInfo, AppClock, Log, ProblemReports
  Platform/            FileSystemActions (open, start), WindowActivation, Windows/Taskbar (position, notification area, auto hide, full screen, light task
                       bar, tool window, keep on top, foreground hook), Windows/ShellLink, Mac/ObjC, Mac/MacStatusItems (NSStatusItem per widget)
src/ThixBar            (Avalonia app)
  App / Program        start-up, setup mode, single instance, tray, sync, the engine and the bar host, a notification when a widget turns red
  MainWindow           MatTitleBar (in the middle "n Widgets aktiv" = pause / resume), MatNav: Widgets, Vorlagen, Datenquellen, Darstellung, Einstellungen;
                       foot: cloud state, version = About; IBarPage.Refresh (F5); Ctrl/Cmd+1…4, +N new widget, +, settings, +B fold
  Bar/                 BarHost (Windows: BarWindow; macOS: MenuBarHost or the floating BarWindow; clicks, one popup at a time), BarWindow, MenuBarHost,
                       BarStrip (a row of chips, live), WidgetChip (ONE code base for the bar, previews and the list), HistoryChart (sparkline and chart),
                       BarPopup (+ WidgetWindow: the window of a widget; WidgetMenuWindow: its menu), BarPreview (Windows task bar + macOS menu bar),
                       WidgetPalette (WidgetColor → tokens / data palette, light and dark), WidgetIcons
  Pages/               WidgetsPage (+ WidgetForm: Allgemein | Quelle | Darstellung | Aktionen, live preview, Jetzt testen, Skript erlauben),
                       TemplatesPage (tiles, Anlegen, Leeres Widget), ConnectionsPage (+ ConnectionForm: Verbindung | Anmeldung, Verbindung testen),
                       BarPage (Darstellung: live preview and the settings of the bar), SettingsPage (Allgemein | Cloud | Updates | Erweitert), AboutPage
  Controls/            WidgetEditors (IconChoice, ColorChoice, ActionEditor – one code base for click and quick actions), ListToolbar, DataTable (+ Pager),
                       PageLayout + FormFields, ActionBar, IconLabel, InfoBar, FormErrors, StatTile, TilePanel, ChartPaint, DataColors
  Tray/ Setup/ Dialogs/  TrayIcon (the widgets with their values, Widgets anzeigen/ausblenden, Alle aktualisieren, Pausieren, Neues Widget), ThixBarSetup,
                       ConfirmDialog, ProblemReportDialog
  Texts                the German words of the model values
tests/ThixBar.Tests    CoreTests, SyncTests, UiTests, PlatformTests; TestData (+ FakeServer), FakeCloud = MatCloud's general sync in memory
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
  apply (the fields of the chosen source and kind, the header value only with a header, the console fields only for UniFi, the place only on
  Windows, the menu bar only on macOS); cards keep their distance; About from the version bottom left; no command palette. **Chrome colours only
  from MatDesktop's theme** (`Mat.*` resources, `Themed(...)`, `MatTheme.ColorOf`); widget colours are `WidgetColor` values mapped by
  `WidgetPalette` onto tokens and the data palette (light and dark); the one value ThixBar gives is its accent `#793393`.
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
  osx-arm64 + osx-x64, `package-macos.sh` → dmg/zip), publish (manifest `thixbar-update.json` with `installer`, rolling releases
  `release-channel` / `nightly-channel`, versioned release `v<version>` on main). GitHub Actions must be enabled for the repository
  (Settings › Actions › General) before the first push builds anything; `gh workflow run desktop.yml --ref dev` works before that.
- MatCloud knows the app id `bar` since contract 1.19.0. ThixLauncher lists ThixBar in its catalog (`AppCatalog`, app id `thixbar`).
