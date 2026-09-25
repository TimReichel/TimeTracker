# TimeTracker

Eine WPF-Tray-App für Windows, die im Hintergrund läuft und trackt, wie du deine Zeit am PC
verbringst — pro Anwendung, pro Kategorie, mit einem eigenen Browser-Dashboard, Fokus-Timer,
optionalem Spotify-Song-Tracking und mehr.

## Features

- **Zeiterfassung** pro aktivem Fenster/Prozess (inkl. Fenstertitel-Aufschlüsselung, z. B. Browser-Tabs)
- **Kategorien**: eingebaute Zuordnung (Entwicklung, Browser, Kommunikation, Büro, System,
  Unterhaltung, Sonstiges) + eigene Overrides + Fenstertitel-Regeln, die Vorrang haben
- **Tageslimits** je Kategorie mit Tray-Benachrichtigung bei Überschreitung
- **Idle-Erkennung** (konfigurierbarer Schwellwert), Inaktivzeit wird separat erfasst
- **Fokus-Timer** (Pomodoro-artig), auch per globalem Hotkey (Strg+Alt+F)
- **Aktivitätsnachweis**: Mausklicks, Tastenanschläge (nur Anzahl, kein Keylogging), grob
  geschätzte Mausdistanz
- **Spotify-Song-Tracking** (optional, siehe unten): welche Songs/Künstler wie lange gehört wurden,
  unabhängig davon ob Spotify gerade das aktive Fenster ist
- **Browser-Dashboard** (`localhost:51234`, tokengeschützt): Retro-Synthwave-Optik mit
  umschaltbarem klassischem Theme, Kategorien-Donut, 13-Wochen-Heatmap, freier Zeitraum,
  Achievements, Wochenvergleich, Export als PDF (Browser-Druckdialog)
- **Automatische Backups** (wöchentlich, plus optional zusätzlich nach OneDrive, falls vorhanden)
- **Wochenberichte** als eigenständige HTML-Datei, automatisch oder manuell über das Tray-Menü
- **Autostart** mit Windows (mit Warnung, falls aus einem Build-Ordner statt einer Veröffentlichung
  gestartet)

## Build & Run

Voraussetzung: .NET 10 SDK, Windows (WPF).

```powershell
dotnet build TimeTracker.sln
dotnet test TimeTracker.sln
```

Die App direkt starten:

```powershell
dotnet run --project TimeTracker
```

Für eine eigenständige, veröffentlichte Version (empfohlen für Autostart, da unabhängig vom
Build-Ordner):

```powershell
dotnet publish TimeTracker -c Release -p:PublishProfile=win-x64
```

Ergebnis landet in `TimeTracker\bin\Release\net10.0-windows\win-x64\publish\TimeTracker.exe`.

## Projektstruktur

```
TimeTracker/            App (WPF, Tray-Icon, kein Hauptfenster beim Start)
  Services/              Tracking, Datenbank, Dashboard-Server, Spotify, Backups, ...
TimeTracker.Tests/       xUnit-Tests
```

Keine sichtbaren Fenster beim Start — alles läuft über das Tray-Icon (Rechtsklick für das Menü,
Linksklick öffnet den Report).

## Spotify-Song-Tracking einrichten (optional)

1. Kostenlos eine App auf [developer.spotify.com/dashboard](https://developer.spotify.com/dashboard)
   anlegen. Als Redirect-URI **exakt** eintragen:
   ```
   http://127.0.0.1:51235/spotify-callback
   ```
2. Die resultierende Client-ID in TimeTracker unter **Einstellungen → Spotify-Song-Tracking** eintragen.
3. Tray-Menü → **Spotify verbinden …** — einmaliger Login im Browser, danach läuft's automatisch.

Login läuft über OAuth 2.0 Authorization Code + PKCE — es wird kein Client-Secret benötigt oder
gespeichert. Angefragter Zugriff ist auf "aktuell abgespielter Song lesen" beschränkt (keine
Wiedergabesteuerung, keine Playlists).

## Datenschutz-Hinweise

- Alle Daten bleiben lokal (`%APPDATA%\TimeTracker\`), es gibt keine Cloud-Anbindung außer dem
  optionalen OneDrive-Backup (kopiert nur in einen bereits vorhandenen, lokal synchronisierten
  OneDrive-Ordner) und dem optionalen Spotify-API-Zugriff.
- Der Aktivitätsnachweis (Mausklicks/Tastenanschläge) protokolliert **nur Zähler**, niemals welche
  Taste gedrückt oder wohin geklickt wurde — kein Keylogging.
- Das Browser-Dashboard läuft nur auf `localhost` und verlangt ein pro Programmstart zufällig
  generiertes Token in der URL.

## Lizenz

Privates Projekt, keine Lizenz vergeben.
