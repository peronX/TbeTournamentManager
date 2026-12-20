namespace TbeTournamentManager.Wpf.Application.Enums
{
    /// <summary>Ablaufzustand des Turniers – ersetzt die Flags newDrawExpected/newDrawGenerated der WinForms-Version.</summary>
    public enum TournamentState
    {
        /// <summary>Kein Turnier vorhanden – nur Admin möglich.</summary>
        NoTournament,
        /// <summary>Turnier angelegt bzw. geladen, wartet auf Auslosung.</summary>
        TournamentCreated,
        /// <summary>Auslosung erstellt, Runde noch nicht gestartet.</summary>
        DrawDone,
        /// <summary>Runde läuft (Countdown aktiv).</summary>
        RoundStarted,
        /// <summary>Runde beendet bzw. gestoppt – Ergebnisse eintragen, neue Auslosung möglich.</summary>
        RoundFinished
    }

    /// <summary>Ergebnis eines Spiels. In der DB als "TeamA" / "TeamB" / "Both" gespeichert.</summary>
    public enum MatchResult
    {
        None,
        TeamA,
        TeamB,
        Draw
    }

    /// <summary>Darstellung des Auslosen-Buttons (deaktiviert / grün / blau).</summary>
    public enum DrawButtonState
    {
        Disabled,
        /// <summary>Auslosung dieser Runde erstellt (grün, vorher shuffle_en).</summary>
        Active,
        /// <summary>Auslosen möglich, aber in dieser Runde noch nicht geklickt (blau, vorher shuffle_bl).</summary>
        Ready
    }
}
