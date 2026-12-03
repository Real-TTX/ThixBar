# ThixBar – Logo

Eine Taskleiste mit drei Widget-Chips, und über dem mittleren das Fenster, das ein Klick öffnet – mit einer kleinen Kurve. Pflaumenfarbene Kachel,
eine Leiste in Graphit, ein Chip in Mint als der lebendige Wert.

| Farbe | Wert | Einsatz |
|---|---|---|
| Akzent | **#793393** | App-Akzent (Pflaume), weißer Text darauf 7,8 : 1; zu keiner anderen Thix-App näher als 1,2 (MatDesign IDENT-04) |
| Kachel-Verlauf | **#B26ACE → #5B2273** | Kachel |
| Leiste | **#2E3547 → #161B26** | die Taskleiste |
| Chip | **#5EEAD4** | der hervorgehobene Wert |
| Fenster | **#FFFFFF**, Kurve **#793393**, Fläche **#C792DD** | das Fenster eines Widgets |

| Datei | Detailstufe | Einsatz |
|---|---|---|
| `logo-icon.svg` | voll (ab 48 px): Fenster mit Zeiger, Kurve mit Fläche und Punkt, Leiste mit Glanzkante und drei Chips | App-Icon (Windows-.ico ab 48 px, macOS-.icns), Fenster, Über-Seite |
| `logo-small.svg` | reduziert (16–32 px): großes Fenster mit dicker Kurve, Leiste mit zwei Chips, Kachel randlos | Favicon, kleine .ico-Größen, Taskleiste |
| `logo-tray.svg` | einfarbig, ohne Kachel: Fenster mit ausgesparter Kurve, Leiste mit ausgesparten Chips | macOS-Menüleiste (Template-Bild, das System färbt es) |
| `logo-cloud.svg` | voll, randlose Kachel mit Wolke | Kachel für Startbildschirme und die MatCloud (auch „maskable“): `png/thixbar-cloud-*.png` |
| `logo-full.svg` | Icon und Wortmarke „Thix**Bar**“ | README, Kopfzeilen, Über-Seiten |

`png/` enthält alle gerenderten Größen. Nach jeder Änderung an einer SVG neu erzeugen:

```
cd tools && npm install && node render-icons.js
```

Das Skript rendert headless (unter Windows mit Playwrights eigener Headless-Shell, sonst mit Edge) und schreibt zusätzlich
`src/ThixBar/Assets/*`: `thixbar.ico`, die Tray-Icons und die Logos. Die macOS-Varianten `png/thixbar-mac-*.png` lassen den Rand frei, den Apple um
die Kachel verlangt; `scripts/package-macos.sh` baut daraus das `.icns`. Das Logo liegt außerdem in der MatCloud unter
`src/MatCloud/wwwroot/img/apps/thixbar*`.
