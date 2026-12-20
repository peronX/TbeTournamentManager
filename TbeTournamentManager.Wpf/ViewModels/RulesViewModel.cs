using TbeTournamentManager.Wpf.Domain.Services;

namespace TbeTournamentManager.Wpf.ViewModels
{
    /// <summary>Eine Regel: Aufzählungszeichen („•“ oder „1.“) und Text.</summary>
    public sealed record RuleItem(string Marker, string Text);

    /// <summary>Ein Regelblock mit Symbol (Segoe MDL2), Überschrift und Regeln.</summary>
    public sealed record RuleSection(string Icon, string Title, IReadOnlyList<RuleItem> Rules);

    /// <summary>
    /// Übersicht der Turnierregeln für das Fenster „Regeln“. Die Zahlen kommen, wo es sie gibt, aus den Konstanten
    /// der Logik, damit die Übersicht nicht veraltet, wenn sich dort etwas ändert.
    /// </summary>
    public sealed class RulesViewModel
    {
        private static RuleItem B(string text) => new("•", text);
        private static RuleItem N(int number, string text) => new($"{number}.", text);

        public IReadOnlyList<RuleSection> LeftSections { get; } = new[]
        {
            new RuleSection("", "Turnier & Ablauf", new[]
            {
                B($"{TournamentService.MinPlayers} bis {TournamentService.MaxPlayers} Spieler. Immer Doppel, " +
                  $"1 bis {RoundPlanner.MaxCourts} Felder (Admin, je Turnier)."),
                B("Vorschlag Rundenzahl: bis jeder einmal gespielt und ausgesetzt hat."),
                B("Je Runde: Auslosen (F5) → Start (F6) → Stop (F7) oder Zeitende → Ergebnisse eintragen."),
                B("Neu auslosen erst, wenn alle Ergebnisse eingetragen sind."),
                B("Rundenmusik (Einstellung): je Runde eine Datei aus dem Musikordner oder eine Datei für alle Runden, " +
                  "die nach jedem Stopp an derselben Stelle weiterläuft. Start-Sound und Stop-Sound (zum Rundenende) optional."),
                B("Startverzögerung (Einstellung, optional): nach „Start“ läuft erst ein großer Countdown, " +
                  "dann beginnen Start-Sound bzw. Musik und die Spielzeit."),
            }),

            new RuleSection("", "Schleifchen & Stärke", new[]
            {
                B($"Sieg: jeder Sieger {DatabaseService.WinPoints} Schleifchen, Verlierer 0 – für alle gleich, egal welche Spielklasse."),
                B($"Unentschieden: alle vier je {DatabaseService.DrawPoints} Schleifchen."),
                B($"Stärke: Sieger +2, Verlierer −2, Unentschieden ±0 (Bereich {DatabaseService.MinStrength}–" +
                  $"{DatabaseService.MaxStrength}). Zählt nur für die Auslosung."),
                B("Ergebnis ändern geht jederzeit – das alte wird ganz zurückgenommen."),
            }),

            new RuleSection("", "Auslosung (nach Vorrang)", new[]
            {
                N(1, $"Damenpartie: Bei mindestens 4 Damen einmal 2 Damen gegen 2 Damen – ab Runde " +
                     $"{RoundPlanner.LadiesMatchRound}, bei kurzen Turnieren in der letzten. Vorher Damen auf verschiedene Felder."),
                N(2, "Durchmischen: möglichst nie derselbe Partner oder Gegner. Wenn doch, die seltenste Paarung; " +
                     "die Vorrunde zählt doppelt."),
                N(3, "Ausgeglichen: Teams möglichst gleich stark. Eine Wiederbegegnung nur, wenn das Spiel sonst " +
                     "deutlich ungleicher wäre."),
                N(4, $"Stärkerunde: jede {RoundPlanner.StrengthRoundInterval}. Runde Starke gegen Starke, Teams trotzdem " +
                     "ausgeglichen – nur ohne zusätzliche Wiederbegegnung, sonst später."),
                B("Damen möglichst mit einem Herrn im Team. Ein reines Damen-Team spielt nur gegen ein Damen-Team."),
            }),

            new RuleSection("", "Aussetzen", new[]
            {
                B("Es setzt aus, wer bisher am meisten gespielt hat."),
                B("Nie zweimal hintereinander. Ein zweites Mal erst, wenn alle einmal ausgesetzt haben."),
                B($"Ungerade Spielerzahl: Aussetzen zählt wie Unentschieden ({DatabaseService.DrawPoints} Schleifchen)."),
                B("Gerade Spielerzahl: ohne Punkte – außer es gab im Turnier schon Aussetz-Punkte. " +
                  "Dann gilt das bis zum Ende, auch rückwirkend."),
            }),
        };

        public IReadOnlyList<RuleSection> RightSections { get; } = new[]
        {
            new RuleSection("", "Stechen um die Plätze 1–3", new[]
            {
                B("Nur bei Gleichstand auf Platz 1–3. Wer einen Platz allein hält, behält ihn."),
                B("Immer Doppel: Punktgleiche spielen gegeneinander. Partner kommen aus den übrigen Spielern, " +
                  "Teams möglichst gleich stark."),
                B($"2 Punktgleiche: 1 Spiel · 3–{PlayoffPlanner.RoundRobinMaxPlayers}: jeder gegen jeden · " +
                  $"ab {PlayoffPlanner.RoundRobinMaxPlayers + 1}: eine Runde."),
                B("Eigene Spielzeit (Vorschlag 5 Min.). Spielpunkte eintragen, Unentschieden möglich."),
                B("Wertung: Sieg 2, Unentschieden 1, Niederlage 0. Reihenfolge: Punkte → Punktdifferenz → erzielte Punkte → " +
                  "direkter Vergleich → sonst geteilter Platz."),
                B("Schleifchen und Stärke ändern sich nicht."),
            }),

            new RuleSection("", "Ausscheiden & Spielerliste", new[]
            {
                B("Knopf am Namen: Spieler scheidet aus – nicht mehr ausgelost, nicht mehr in Punkteliste und Plätzen. " +
                  "Seine Punkte bleiben gespeichert."),
                B("Laufende Runde: Sein Feld wird zu Ende gespielt und eingetragen."),
                B("Passt die Auslosung nicht mehr zu den Spielern, wird vor dem Start automatisch neu ausgelost."),
                B("Zurückholen: Liste „Ausgeschieden“ in der Fußleiste (nicht im Stechen)."),
                B("Wer im Turnier schon gespielt hat, kann in der Spieler-Tabelle nur deaktiviert werden, " +
                  "nicht gelöscht oder umbenannt."),
            }),

            new RuleSection("", "Absicherung", new[]
            {
                B("„Start zurück“: nimmt einen Rundenstart zurück, solange kein Ergebnis eingetragen und die App " +
                  "nicht neu gestartet ist (nicht im Stechen)."),
                B($"Vor jedem neuen Turnier: Sicherung in „Backups“ (die letzten {DatabaseService.MaxBackups} bleiben)."),
                B("Neues Turnier: Schleifchen und Zähler auf 0, Stärke auf Ausgangswert. Ausgeschiedene können zurückkommen."),
                B("Start und Ergebnisse werden immer vollständig oder gar nicht gespeichert."),
                B("Schließen während einer Runde fragt vorher nach."),
            }),
        };
    }
}
