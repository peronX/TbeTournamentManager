# Schleifchenturnier Manager

Windows-Programm für Badminton-Schleifchenturniere: lost jede Runde neue Doppel aus, lässt die Spielzeit mit
Musik ablaufen und führt den Punktestand – bis zur Siegerehrung.

![Hauptansicht während einer Runde](docs/hauptansicht.png)

## Funktionen

- **Faire Auslosung** auf 1–6 Feldern: ähnlich starke Teams spielen gegeneinander, Partner und Gegner wechseln,
  Aussetzen wird gerecht verteilt.
- **Rundenzeit mit Musik**: großer Countdown, eigene Musik je Runde oder eine durchlaufende Datei,
  optional Start- und Stop-Sound (z. B. Horn zum Rundenende).
- **Ergebnisse per Knopfdruck** (Sieg / Unentschieden) und Punktestand jederzeit.
- **Plätze ausspielen**: Gleichstand auf den Plätzen 1–3 wird im Doppel ausgespielt.
- **Planungshilfen**: Vorschlag für die Rundenzahl, berechnete Endzeit, Ein- und Ausstieg von Spielern im laufenden Turnier.

## Download

Die fertige Version gibt es unter [**Releases**](../../releases): ZIP entpacken und
`TbeTournamentManager.Wpf.exe` starten – ohne Installation, für Windows 10/11 (64 bit).
Den Ordner an einen beschreibbaren Ort legen (nicht nach `C:\Programme`). Musik wird nicht mitgeliefert.

## Selbst bauen

Mit dem [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0):

```
dotnet publish TbeTournamentManager.Wpf/TbeTournamentManager.Wpf.csproj -p:PublishProfile=FolderProfile
```

Das Ergebnis liegt in `TbeTournamentManager.Wpf/bin/Release/publish`.

Release-ZIP bauen (mit leerer Datenbank, Version aus dem csproj, danach wird sie hochgezählt):

```
powershell -ExecutionPolicy Bypass -File .\build-release.ps1
```

Die ZIP landet in `releases/`. Mit `-Next Minor` bzw. `-Next Major` wird stärker hochgezählt, `-Tag` legt den Git-Tag an.
Technik: C# / WPF (.NET 8), SQLite, NAudio, CommunityToolkit.Mvvm.

## Lizenz

Der Quellcode steht unter der [MIT-Lizenz](LICENSE). Ausgenommen ist das Vereinslogo des TB Eltville
(`TbeTournamentManager.Wpf/Assets/Images/logo.png`): Es ist nicht Teil der MIT-Lizenz und darf ohne Zustimmung
des Vereins nicht anderweitig verwendet werden. Lizenzen der verwendeten Bibliotheken:
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
