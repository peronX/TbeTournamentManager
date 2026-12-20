# Schleifchenturnier Manager

Windows-Programm zur Durchführung eines Badminton-Schleifchenturniers: Doppel werden jede Runde neu ausgelost,
die Spielzeit läuft mit Musik herunter, Ergebnisse werden per Knopfdruck eingetragen und am Ende werden die
Plätze ermittelt – bei Gleichstand auch per Stechen.

## Funktionen

- **Spielerverwaltung** mit Stärke (1–40) und Geschlecht; Spieler können während des Turniers aus- und wieder einsteigen.
- **Auslosung je Runde** auf 1 bis 6 Feldern: ähnlich starke Spieler bilden Teams, gleich starke Teams spielen
  gegeneinander. Partner und Gegner wiederholen sich möglichst nicht, Aussetzen wird gerecht verteilt.
- **Ergebnisse** per Knopf (Sieg / Unentschieden); Aussetzer erhalten Punkte wie bei einem Unentschieden.
- **Rundenzeit** mit großer Restzeit-Anzeige, optionaler Startverzögerung (großer Countdown) und „Start zurück“.
- **Musik**: je Runde eine eigene Datei aus einem Musikordner oder eine Datei für alle Runden, die nach jedem
  Stopp an derselben Stelle weiterläuft. Optional Start-Sound und Stop-Sound (z. B. Countdown mit Horn),
  der genau mit der Spielzeit endet.
- **Punktestand** jederzeit einsehbar; **Plätze ausspielen**: bei Gleichstand auf den Plätzen 1–3 wird im Doppel
  mit Spielpunkten gestochen, ohne die Schleifchen zu verändern.
- **Zeitplanung**: Vorschlag für die Rundenzahl und berechnete Endzeit des Turniers.
- **Sicherung** des bisherigen Turniers vor jedem neuen Turnier; „Daten löschen“ leert die Datenbank, um das
  Programm ohne alte Daten weiterzugeben.

## Download und Start

Voraussetzung: Windows 10 oder 11, 64 bit. Eine Installation oder ein separates .NET ist nicht nötig.

1. Unter **Releases** die ZIP-Datei herunterladen und entpacken.
2. Den Ordner an einen beschreibbaren Ort legen, z. B. `C:\Schleifchenturnier`, die Dokumente oder einen USB-Stick –
   **nicht** nach `C:\Programme`, denn das Programm speichert seine Daten im Unterordner `Data`.
3. `TbeTournamentManager.Wpf.exe` starten. Erscheint „Der Computer wurde durch Windows geschützt“, über
   „Weitere Informationen“ → „Trotzdem ausführen“ starten (die Datei ist nicht signiert).

Musik wird nicht mitgeliefert: In der **Einstellung** einen eigenen Musikordner bzw. eine Musikdatei (mp3/mp4) wählen.

## Bedienung in Kürze

1. **Einstellung** öffnen, über **Spieler-Tabelle** die Spieler anlegen, Musik wählen.
2. Anzahl Felder, Runden und Minuten je Runde festlegen und **Neues Turnier erstellen**.
3. In der Hauptansicht **Auslosen** (F5), **Start** (F6), am Ende oder vorzeitig **Stop** (F7).
4. Je Feld den Sieger oder Unentschieden eintragen, dann die nächste Runde auslosen.
5. Über **Punktestand** die Tabelle ansehen und bei Bedarf die **Plätze ausspielen**.

Die Turnierregeln im Detail zeigt das Programm über das Buch-Symbol in der Kopfleiste (F1).

## Selbst bauen

Benötigt das [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```
dotnet build TbeTournamentManager.Wpf/TbeTournamentManager.Wpf.csproj -c Release
```

Eigenständige Version zum Weitergeben (Ordner `TbeTournamentManager.Wpf/bin/Release/publish`):

```
dotnet publish TbeTournamentManager.Wpf/TbeTournamentManager.Wpf.csproj -p:PublishProfile=FolderProfile
```

Technik: C# / WPF (.NET 8), CommunityToolkit.Mvvm, SQLite (Microsoft.Data.Sqlite), NAudio.

## Daten

Alle Daten liegen lokal in `Data/tournament.db` (SQLite). Die Datei im Repository ist leer. Bitte keine
Datenbank mit echten Spielerdaten committen – Kopien wie `tournament - Copy.db` sind per `.gitignore` ausgeschlossen.
