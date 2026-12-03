<p align="center"><img src="branding/png/thixbar-full.png" alt="ThixBar" width="420"></p>

# ThixBar

Widgets für die **Taskleiste von Windows** und die **Menüleiste des Mac** (C#, Avalonia mit MatDesktop). Ein Wert auf einen Blick – ein Klick
öffnet sein Fenster mit Kurve, Details und Schnellaktionen:

- **Dieser Computer:** Prozessorlast und -temperatur, Arbeitsspeicher, Netzwerk (Download / Upload), Speicherplatz, Akku, Laufzeit
- **Home Assistant:** der Zustand einer Entität, „8 Lichter an“, die Summe mehrerer Sensoren (Leistung) – und Dienste wie `light.turn_off` per Klick
- **UniFi:** WAN-Bandbreite, Geräte im Netz, Internet-Status mit Latenz – UniFi-OS-Konsole (UDM, UCG, Cloud Key) oder klassische Network-Anwendung,
  lokales Konto oder API-Schlüssel
- **Web / REST-API:** ein Wert per JSON-Pfad (`data.items[0].value`) oder die erste Zeile einer Antwort, mit geheimem Header
- **Eigene Skripte:** PowerShell, PowerShell 7, zsh / cmd – die Ausgabe wird zum Widget: Text, eine Zahl mit Einheit oder JSON mit `text`, `value`,
  `status` (ok / warning / critical), `icon`, `color`, `tooltip`, `details`
- **Ping** und **Weltzeit**
- **Aussehen:** Symbol, Beschriftung, Format mit Platzhaltern (`↓ {value} {unit}|↑ {value2} {unit}`), Farben, Schwellen (gelb / rot, auch
  „niedrig ist schlecht“), kleine Kurve, Kacheln oder schlicht, Schriftgröße
- **Aktionen:** Klick und bis zu sechs Schnellaktionen – Web-Adresse, Skript, Programm, Home-Assistant-Dienst, aktualisieren; Rechtsklick für das Menü
  des Widgets (Intervall, verschieben, pausieren, hier ausblenden)
- **Vorlagen** für alles oben – anlegen, anpassen, fertig
- **Datenquellen** für Home Assistant, UniFi und Web-Dienste: Adresse einmal, Widgets lesen daraus; Token, Passwort und API-Schlüssel bleiben auf
  jedem Computer
- **Sicher:** ein Skript von einem anderen Gerät läuft erst, wenn du es auf diesem Computer erlaubst; Administratoren können Skripte, Netzwerk,
  Cloud und Updates per Richtlinie sperren

Mit der ThixCloud (MatCloud) sind deine Widgets und Datenquellen auf jedem PC und Mac gleich.

![Die Widgets in der Taskleiste und in der Menüleiste](docs/images/bar-preview-dark.png)

## Screenshots

| Widgets | Das Fenster eines Widgets |
|---|---|
| ![Die Widgets mit Live-Wert, Zustand und Cloud](docs/images/main-widgets-dark.png) | ![Download und Upload, Kurve, Details, Schnellaktionen](docs/images/widget-window-dark.png) |

| Ein Widget | Darstellung eines Widgets |
|---|---|
| ![Allgemein, Quelle, Darstellung, Aktionen – mit Live-Vorschau](docs/images/main-widget-light.png) | ![Symbol, Beschriftung, Format, Farben, Schwellen](docs/images/main-widget-look-dark.png) |

| Skript als Quelle | Vorlagen |
|---|---|
| ![PowerShell mit JSON-Ausgabe](docs/images/main-widget-script-dark.png) | ![CPU, Netzwerk, Home Assistant, UniFi, REST, Skripte](docs/images/main-templates-light.png) |

| Datenquellen | Darstellung der Leiste |
|---|---|
| ![Home Assistant, UniFi, Web-Dienste](docs/images/main-connections-light.png) | ![Platz, Stil, Schriftgröße, Vollbild](docs/images/main-bar-dark.png) |

| Menü eines Widgets | Einstellungen |
|---|---|
| ![Rechtsklick: Details, Intervall, verschieben, ausblenden](docs/images/widget-menu-light.png) | ![Autostart, Erscheinungsbild, Benachrichtigungen](docs/images/main-settings-light.png) |

## Installieren

- **Windows:** `ThixBarSetup.exe` aus den [Releases](https://github.com/Real-TTX/ThixBar/releases) – oder über den **ThixLauncher**.
- **macOS:** `ThixBar-macOS-arm64.dmg` (Apple Silicon) bzw. `-x64.dmg` (Intel), ThixBar nach „Programme“ ziehen. Ohne Developer-ID-Signatur fragt
  Gatekeeper einmal (Rechtsklick › Öffnen).

ThixBar startet bei der Anmeldung unsichtbar mit seinen Widgets, aktualisiert sich selbst (auf Wunsch vollautomatisch) und lebt im Infobereich /
in der Menüleiste.

## Wo die Widgets sitzen

- **Windows 10 und 11:** in der Taskleiste links vom Infobereich (oder am linken Rand), hell oder dunkel wie die Taskleiste – oder schwebend über der
  Taskleiste bzw. oben in der Mitte. Bei Vollbild-Programmen tritt die Leiste zur Seite; blendet sich die Taskleiste selbst aus, zeigt ThixBar die
  Widgets schwebend. Der Abstand zum Infobereich ist einstellbar (z. B. neben das Wetter-Widget von Windows).
- **macOS:** jedes Widget ein eigener Eintrag in der Menüleiste (mit Symbol im Stil der Menüleiste) – oder eine schwebende Leiste.

## Skripte

Ein Skript gibt eine Zeile Text aus (eine Zahl darin ist der Wert) – oder JSON:

```powershell
$service = Get-Service -Name 'Spooler'
@{ text = $service.Status.ToString(); status = if ($service.Status -eq 'Running') { 'ok' } else { 'critical' };
   details = @{ Dienst = $service.DisplayName } } | ConvertTo-Json -Compress
```

Felder: `text`, `value`, `value2`, `unit`, `status` (`ok` | `warning` | `critical`), `icon`, `color` (`green`, `blue`, `amber`, `red`, `violet`, …),
`tooltip`, `details` (Objekt). Variablen: `THIXBAR_WIDGET`, `THIXBAR_WIDGET_ID`, `THIXBAR_LAST`.

## Entwickeln

Siehe [CLAUDE.md](CLAUDE.md): Aufbau, Build, Tests, Snapshots, Versionen und CI.

```
dotnet build ThixBar.slnx
dotnet test tests/ThixBar.Tests
dotnet run --project src/ThixBar
```

Einige Symbole der Widgets sind nach [Lucide](https://lucide.dev) gezeichnet (ISC-Lizenz).
