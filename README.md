<p align="center"><img src="branding/png/thixbar-full.png" alt="ThixBar" width="420"></p>

# ThixBar

Widgets für die **Taskleiste von Windows** und die **Menüleiste des Mac** (C#, Avalonia mit MatDesktop). Ein Widget ist ein **Control** mit
seinen **Werten**: jeder Wert hat seine eigene Quelle – drei Entitäten derselben Home-Assistant-Datenquelle, Download und Upload, jedes
Laufwerk – und das Widget zeigt sie als **Text, übereinander, Kurve, Balken, Ring oder Schalter**. Ein Klick öffnet sein Fenster mit Kacheln,
Kurven, den Schaltern von Home Assistant, Details und Schnellaktionen:

- **Dieser Computer:** Prozessorlast und -temperatur, Arbeitsspeicher, Netzwerk (Download und Upload als zwei Werte), Laufwerke (belegt in % oder frei
  in GB – das Systemlaufwerk, eines oder **alle Laufwerke**, jedes ein eigener Wert), Akku, Laufzeit
- **Home Assistant:** der Zustand einer Entität, „8 Lichter an“, die Summe mehrerer Sensoren, ein **Raum** (Temperatur und Lichter in der Leiste,
  alles darin im Fenster); im Fenster **schalten** (Licht, Steckdose, Ventilator), **dimmen**, **Thermostat** (Soll-Temperatur mit − / +, Modus),
  Rollos, Szenen, Player; als Klick **schalten** oder **das Dashboard** von Home Assistant in einem eigenen Fenster öffnen (angemeldet mit dem Token
  der Datenquelle)
- **Energiefluss – das Energie-Dashboard von Home Assistant ohne Einrichtung:** ThixBar liest, was dort eingetragen ist (Netz, Solar, Akku, Haus,
  Gas, Wasser, Geräte), die Leistung jetzt aus den Leistungssensoren des Dashboards (ab Home Assistant 2025.12) und die Energie von heute aus seiner
  Statistik – die Flüsse dazwischen gerechnet wie Home Assistant selbst. In der Leiste Sonne → Haus → Netz mit laufenden Punkten und der Ladung des
  Akkus; im Fenster der Energiefluss wie im Dashboard (Kreise, Linien mit Punkten je nach Leistung, der Ring des Hauses nach Herkunft), „Jetzt“
  und „Heute“, Autarkie, Gas, Wasser und die Geräte; ein Klick öffnet das Energie-Dashboard selbst
- **UniFi:** WAN-Bandbreite, Geräte im Netz, Internet-Status mit Latenz – UniFi-OS-Konsole (UDM, UCG, Cloud Key) oder klassische Network-Anwendung,
  lokales Konto oder API-Schlüssel
- **FRITZ!Box (AVM):** die **Internet-Geschwindigkeit** jetzt (Download und Upload, Skala = die Leitung), die Leitung, Internet-Status (seit wann,
  IP von außen), Geräte online – und das **Gästenetz** als Schalter: ein Klick in der Leiste, der Schalter im Fenster oder eine Schnellaktion
  („Gästenetz ein / aus / umschalten“) schaltet es. Ohne Anmeldung über den UPnP-Status der Box (Heimnetz › Netzwerk › Netzwerkeinstellungen
  › „Statusinformationen über UPnP übertragen“), mit einem FRITZ!Box-Benutzer über TR-064 (System › FRITZ!Box-Benutzer; zum Schalten mit dem
  Recht „FRITZ!Box Einstellungen“). „Verbindung testen“ sagt, was geht: Modell, FRITZ!OS, Anmeldung, UPnP-Status, das Recht zum Schalten
- **Web / REST-API:** ein Wert per JSON-Pfad (`data.items[0].value`) oder die erste Zeile einer Antwort, mit geheimem Header
- **Eigene Skripte:** PowerShell, PowerShell 7, zsh / cmd – die Ausgabe wird zum Widget: Text, eine Zahl mit Einheit oder JSON mit `text`, `value`,
  `status` (ok / warning / critical), `icon`, `color`, `tooltip`, `details`
- **Ping** und **Weltzeit**
- **Darstellung:** Text, übereinander (z. B. ↑ / ↓ wie ein Netzwerkmonitor), Kurve (Linie mit Fläche, Linie, Säulen – Breite, Anzahl Messungen,
  Stärke, eine Skala oder jede ihre eigene), Balken übereinander, Ringe, Schalter; der Text daneben, darauf oder gar nicht
- **Farben:** alle frei – Symbol, Beschriftung, Text, Hintergrund, Grund von Kurve/Balken/Ring und jeder Wert: aus dem Theme (folgt hell und dunkel)
  oder eine eigene Farbe (Farbfeld, Hex, Deckkraft)
- **Werte:** Name, Symbol (z. B. Pfeile), Format mit Platzhaltern (`{value} {unit}`), Einheit, Nachkommastellen, Skala, Schwellen (gelb / rot, auch
  „niedrig ist schlecht“), **Mindestbreite** – Zahlen behalten ihre Breite (die des größten Werts der Skala, und nie schmaler, solange ThixBar läuft),
  damit die Widgets daneben nicht springen
- **Aktionen:** Klick und bis zu sechs Schnellaktionen – Web-Adresse, Skript, Programm, Home-Assistant-Dienst, schalten, Dashboard, FRITZ!Box-Gästenetz, aktualisieren; Rechtsklick für das Menü
  des Widgets (Intervall, verschieben, pausieren, hier ausblenden)
- **Vorlagen** für alles oben – anlegen, anpassen, fertig
- **Datenquellen** für Home Assistant, UniFi, FRITZ!Box und Web-Dienste: einmal anlegen, beliebig viele Werte lesen daraus (was mehrere Werte eines Widgets
  brauchen, wird nur einmal abgefragt); Token, Passwort, Kennwort und API-Schlüssel bleiben auf jedem Computer
- **Sicher:** ein Skript von einem anderen Gerät läuft erst, wenn du es auf diesem Computer erlaubst; Administratoren können Skripte, Netzwerk,
  Cloud und Updates per Richtlinie sperren

Mit der MatCloud sind deine Widgets und Datenquellen auf jedem PC und Mac gleich.

![Die Widgets in der Taskleiste und in der Menüleiste](docs/images/bar-preview-dark.png)

## Screenshots

| Widgets | Das Fenster eines Widgets |
|---|---|
| ![Die Widgets mit Live-Wert, Zustand und Cloud](docs/images/main-widgets-dark.png) | ![Upload und Download, Kurven, Details, Schnellaktionen](docs/images/widget-window-dark.png) |

| Die FRITZ!Box als Datenquelle | Die Internet-Geschwindigkeit der FRITZ!Box |
|---|---|
| ![Benutzer und Kennwort, wo die Box ihre Benutzer hat, was „Verbindung testen“ fand](docs/images/main-connection-fritz-light.png) | ![Upload und Download mit Kurve, Skala = Leitung](docs/images/widget-fritz-dark.png) |

| Ein Raum von Home Assistant | Der Energiefluss von Home Assistant |
|---|---|
| ![Licht schalten und dimmen, Thermostat, Rollo, Szene](docs/images/widget-room-dark.png) | ![Solar, Haus, Netz und Akku – jetzt und heute, ohne Einrichtung](docs/images/widget-energy-dark.png) |

| Die Werte eines Widgets | Entitäten von Home Assistant auswählen |
|---|---|
| ![Jeder Wert mit seiner Quelle und seinem Aussehen](docs/images/main-widget-values-light.png) | ![Suche, Arten mit Anzahl, nach Räumen, mit dem Zustand jetzt](docs/images/main-entity-picker-light.png) |

| Ein Widget | Darstellung eines Widgets |
|---|---|
| ![Allgemein, Werte, Darstellung, Aktionen – mit Live-Vorschau](docs/images/main-widget-light.png) | ![Kurve, Balken, Ring, Schalter – Farben, Schrift](docs/images/main-widget-look-dark.png) |

| Skript als Quelle | Vorlagen |
|---|---|
| ![PowerShell mit JSON-Ausgabe](docs/images/main-widget-script-dark.png) | ![CPU, Netzwerk, Home Assistant, UniFi, FRITZ!Box, REST, Skripte](docs/images/main-templates-light.png) |

| Datenquellen | Darstellung der Leiste |
|---|---|
| ![Home Assistant, UniFi, FRITZ!Box, Web-Dienste](docs/images/main-connections-light.png) | ![Platz, Stil, Schriftgröße, Vollbild](docs/images/main-bar-dark.png) |

| Menü eines Widgets | Einstellungen |
|---|---|
| ![Rechtsklick: Details, Intervall, verschieben, ausblenden](docs/images/widget-menu-light.png) | ![Autostart, Erscheinungsbild, Benachrichtigungen](docs/images/main-settings-light.png) |

## Installieren

- **Windows:** `ThixBarSetup.exe` aus den [Releases](https://github.com/Real-TTX/ThixBar/releases) – oder über den **MatLauncher**.
- **macOS:** `ThixBar-macOS-arm64.dmg` (Apple Silicon) bzw. `-x64.dmg` (Intel), ThixBar nach „Programme“ ziehen. Ohne Developer-ID-Signatur fragt
  Gatekeeper einmal (Rechtsklick › Öffnen).
- **Linux** (x64): `ThixBar-linux-x64.tar.gz` entpacken und `./install.sh` starten – ohne Root-Rechte; `./install.sh --remove` entfernt es wieder.

ThixBar startet bei der Anmeldung unsichtbar mit seinen Widgets, aktualisiert sich selbst (auf Wunsch vollautomatisch) und lebt im Infobereich /
in der Menüleiste. **Anwendung ins Tray minimieren** (Einstellungen › Allgemein, auch beim Installieren gefragt, an als Standard): an – Schließen
legt das Fenster weg, ThixBar läuft mit seinen Widgets weiter; auf dem Mac steht ThixBar nur bei offenem Fenster im Dock, sonst nur in der
Menüleiste. Aus – kein Symbol im Infobereich, Schließen beendet ThixBar, auf dem Mac ein normales Programm im Dock.
Tray-Standard (entschieden 13.12.2026): Tray **an**, Autostart **an**; fehlt der Wert in settings.json (bestehende Installation), gilt der Standard. Auf einem Mac ungetestet.

## Wo die Widgets sitzen

- **Windows 10 und 11:** in der Taskleiste rechts (vor dem Infobereich) oder links, hell oder dunkel wie die Taskleiste – oder schwebend über der
  Taskleiste bzw. oben. Die Widgets **weichen Start, der Suche, den Programmen und dem Wetter-Widget von selbst aus** (UI Automation liest, wo
  die Taskleiste ihre Knöpfe hat); reicht der Platz nicht – ein kleiner Bildschirm, viele Programme –, zeigen sie die ersten Widgets und „+n“ für
  den Rest (ein Klick öffnet sie). **Verschieben:** die Widgets in der Taskleiste einfach mit der Maus ziehen – links oder rechts, so weit wie
  gewünscht. Alle Rahmen einer Leiste sind gleich hoch. Bei Vollbild-Programmen tritt die Leiste zur Seite; blendet sich die Taskleiste selbst
  aus, zeigt ThixBar die Widgets schwebend.
- **macOS:** jedes Widget ein eigener Eintrag in der Menüleiste (mit Symbol im Stil der Menüleiste) – oder eine schwebende Leiste.

## Skripte

Ein Skript gibt eine Zeile Text aus (eine Zahl darin ist der Wert) – oder JSON:

```powershell
$service = Get-Service -Name 'Spooler'
@{ text = $service.Status.ToString(); status = if ($service.Status -eq 'Running') { 'ok' } else { 'critical' };
   details = @{ Dienst = $service.DisplayName } } | ConvertTo-Json -Compress
```

Felder: `text`, `value`, `unit`, `min`, `max`, `status` (`ok` | `warning` | `critical`), `icon`, `color` (`green`, `blue`, `amber`, `red`,
`violet`, … oder `#FF8800`), `tooltip`, `details` (Objekt). **Mehrere Werte** auf einmal: `{"values": [{"label": "C:", "value": 63, "unit": "%"}, …]}` –
jeder wird ein eigener Wert des Widgets. Variablen: `THIXBAR_WIDGET`, `THIXBAR_WIDGET_ID`, `THIXBAR_LAST`.

## Entwickeln

Siehe [CLAUDE.md](CLAUDE.md): Aufbau, Build, Tests, Snapshots, Versionen und CI.

```
dotnet build ThixBar.slnx
dotnet test tests/ThixBar.Tests
dotnet run --project src/ThixBar
```

Einige Symbole der Widgets sind nach [Lucide](https://lucide.dev) gezeichnet (ISC-Lizenz).
