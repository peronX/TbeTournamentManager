using TbeTournamentManager.Wpf.Application.Enums;
using TbeTournamentManager.Wpf.Domain.Models;
using TbeTournamentManager.Wpf.Infrastructure;

namespace TbeTournamentManager.Wpf.Domain.Services
{
    /// <summary>Zustand eines (geladenen) Turniers.</summary>
    public record TournamentSnapshot(
        bool Exists,
        int ActualRoundId,
        int NumberOfRounds,
        int MinutesPerRound,
        List<Matches> Matches,
        List<Player> SkippedPlayers,
        int? PauseMinutes = null,
        int Courts = RoundPlanner.DefaultCourts);

    /// <summary>Feststehende Plätze, auszuspielende Gruppen und der Spielplan des Stechens.</summary>
    public record PlayoffPreview(PodiumStanding Standing, List<PlayoffMatch> Matches)
    {
        public bool HasTies => Standing.TieGroups.Count > 0;
        public int Rounds => Matches.Count == 0 ? 0 : Matches.Max(m => m.Round);
    }

    /// <summary>Gespeichertes Stechen: Spiele, bereits gestartete Runden und Spieldauer in Minuten.</summary>
    public record PlayoffSnapshot(List<PlayoffMatch> Matches, HashSet<int> StartedRounds, int Minutes)
    {
        public bool Exists => Matches.Count > 0;
    }

    /// <summary>Rangfolge rund um das Podium und die Bilanz der Spieler im Stechen.</summary>
    public record PodiumResult(List<PodiumPlace> Places, List<PlayoffStats> Stats, bool PlayoffPending);

    /// <summary>
    /// Turnierablauf – Logik, die in der WinForms-Version im Code-Behind von FormTournament/FormAdmin lag.
    /// Fachlich unverändert, nur ohne UI-Zugriffe.
    /// </summary>
    public class TournamentService
    {
        private const int TournamentId = 1;

        /// <summary>Lädt das zuletzt gespeicherte Turnier (vorher: Konstruktor von FormTournament).</summary>
        public TournamentSnapshot LoadCurrentTournament()
        {
            var tournament = DatabaseService.GetTournamentById(TournamentId);

            if (tournament == null || tournament.NumberOfRounds <= 0)
                return new TournamentSnapshot(false, 0, 0, 0, new(), new());

            int actRoundId = tournament.ActualRound;
            var matches = actRoundId > 0 ? DatabaseService.GetMatchesByRoundId(actRoundId) : new List<Matches>();
            var skipped = new List<Player>();

            if (matches.Count > 0)
                skipped = DatabaseService.GetPlayersNotInMatches(matches);
            else
                actRoundId = 0;

            return new TournamentSnapshot(true, actRoundId, tournament.NumberOfRounds, tournament.LenghtOfRound, matches, skipped,
                tournament.PauseMinutes, CourtsOf(tournament));
        }

        /// <summary>Eingestellte Feldzahl eines Turniers (alte Turniere ohne Angabe: 4).</summary>
        private static int CourtsOf(Tournament? tournament) =>
            RoundPlanner.ClampCourts(tournament?.Courts ?? RoundPlanner.DefaultCourts);

        /// <summary>Eingestellte Feldzahl des aktuellen Turniers.</summary>
        public int GetCourts() => CourtsOf(DatabaseService.GetTournamentById(TournamentId));

        public int GetOpenMatchesCount(int roundId) => DatabaseService.GetOpenMatchesCount(roundId);

        /// <summary>Ist die zuletzt erstellte Auslosung eine Stärkerunde (Stärkste gegen Stärkste)?</summary>
        public bool IsDrawStrengthRound { get; private set; }

        /// <summary>Neue Auslosung erstellen. Die Regeln und ihre Prioritäten stehen in <see cref="RoundPlanner"/>.</summary>
        public (List<Matches> Matches, List<Player> SkippedPlayers) CreateDraw(int actRoundId)
        {
            // when all players have been skipped one time, reset the skipped fields
            if (DatabaseService.HasAllPlayersSkippedOneTime())
                DatabaseService.ClearSkippeds();

            List<Player> players = PlayerRepository.GetAll(false);
            var tournament = DatabaseService.GetTournamentById(TournamentId);

            var history = new RoundHistory
            {
                Partners = DatabaseService.LoadPartnerMeetings(),
                Opponents = DatabaseService.LoadOpponentMeetings(),
                LastRound = actRoundId,
                LastStrengthRound = DatabaseService.GetLastStrengthRound(),
                TotalRounds = tournament?.NumberOfRounds ?? 0
            };

            RoundPlan plan = RoundPlanner.PlanRound(players, history, actRoundId + 1, maxCourts: CourtsOf(tournament));
            IsDrawStrengthRound = plan.IsStrengthRound;

            return (plan.Matches, plan.SkippedPlayers);
        }

        /// <summary>
        /// Stimmt die Auslosung noch mit den aktiven Spielern überein? Nein, sobald seit dem Auslosen
        /// jemand deaktiviert (ausgeschieden) oder aktiviert wurde – dann muss neu ausgelost werden.
        /// </summary>
        public bool IsDrawCurrent(List<Matches> matches, List<Player> skippedPlayers)
        {
            var active = PlayerRepository.GetAll(false).Select(p => p.Id).ToHashSet();

            var drawn = matches
                .SelectMany(m => new[] { m.TeamA.PlayerA.Id, m.TeamA.PlayerB.Id, m.TeamB.PlayerA.Id, m.TeamB.PlayerB.Id })
                .Concat(skippedPlayers.Select(p => p.Id))
                .ToHashSet();

            return active.SetEquals(drawn);
        }

        /// <summary>Spieler scheidet aus dem laufenden Turnier aus: er wird nicht mehr ausgelost, seine Punkte bleiben.</summary>
        public void RetirePlayer(int playerId) => DatabaseService.SetPlayerRetired(playerId, true);

        /// <summary>Ausgeschiedenen Spieler wieder mitspielen lassen.</summary>
        public void ReactivatePlayer(int playerId) => DatabaseService.SetPlayerRetired(playerId, false);

        public List<Player> GetRetiredPlayers() => DatabaseService.GetRetiredPlayers();

        /// <summary>Anzahl der Aussetzer je Spieler-Id im laufenden Turnier (nur gestartete Runden).</summary>
        public Dictionary<int, int> GetSkipCounts() => DatabaseService.GetSkipCounts();

        /// <summary>Wie viele frühere Aussetzer beim letzten <see cref="StartRound"/> nachträglich Punkte bekommen haben.</summary>
        public int LastRetroCompensatedSkips { get; private set; }

        /// <summary>
        /// Runde starten und speichern. Liefert true, wenn die Aussetzer einen Punkteausgleich bekommen haben
        /// (Punkte wie bei einem Unentschieden).
        /// </summary>
        public bool StartRound(List<Matches> matches, List<Player> skippedPlayers, int newRoundId)
        {
            if (matches.Count == 0)
                throw new InvalidOperationException(
                    $"Für eine Runde werden mindestens {RoundPlanner.PlayersPerCourt} aktive Spieler gebraucht.");

            // alles in einer Transaktion: bei einem Fehler bleibt die Datenbank auf dem Stand vor dem Start
            RoundStartUndo? undo = null;
            var (compensate, retro) = DatabaseService.RunInTransaction((conn, tx) =>
            {
                // Stand vor dem Start merken, damit ein versehentlicher Start zurückgenommen werden kann
                undo = new RoundStartUndo(newRoundId, matches.Count, IsDrawStrengthRound,
                    DatabaseService.LoadPlayerCounters(conn, tx), DatabaseService.LoadSkipLog(conn, tx));
                return SaveRoundStart(matches, skippedPlayers, newRoundId, conn, tx);
            });

            _undo = undo;
            IsDrawStrengthRound = false;
            LastRetroCompensatedSkips = retro;
            return compensate;
        }

        // ---------------------------------------------------------------- Rundenstart zurücknehmen

        private sealed record RoundStartUndo(int Round, int MatchCount, bool IsStrengthRound,
            List<DatabaseService.PlayerCounters> Players, List<DatabaseService.SkipLogEntry> SkipLog);

        /// <summary>Nur im Speicher: nach einem Neustart der App kann ein Start nicht mehr zurückgenommen werden.</summary>
        private RoundStartUndo? _undo;

        /// <summary>Kann der Start der Runde <paramref name="round"/> zurückgenommen werden (ohne DB-Abfrage)?</summary>
        public bool HasUndoForRound(int round) => _undo != null && _undo.Round == round;

        /// <summary>Wurde in der Runde schon ein Ergebnis eingetragen? Dann geht Zurücknehmen nicht mehr.</summary>
        public bool HasResults(int round) =>
            _undo != null && DatabaseService.GetOpenMatchesCount(round) < _undo.MatchCount;

        /// <summary>Etwas hat sich geändert, das beim Zurücknehmen verloren ginge (z. B. Spieler-Tabelle gespeichert).</summary>
        public void InvalidateUndo() => _undo = null;

        /// <summary>
        /// Nimmt den letzten Rundenstart zurück: Die Datenbank steht danach wie vor dem Start, die Auslosung kann
        /// erneut gestartet werden. Nur, solange in der Runde noch kein Ergebnis eingetragen ist.
        /// </summary>
        public void UndoRoundStart(int round)
        {
            if (!HasUndoForRound(round))
                throw new InvalidOperationException("Dieser Rundenstart kann nicht mehr zurückgenommen werden.");
            if (HasResults(round))
                throw new InvalidOperationException("In dieser Runde wurden schon Ergebnisse eingetragen.");

            var undo = _undo!;
            DatabaseService.RunInTransaction((conn, tx) =>
                DatabaseService.UndoRoundStart(undo.Round, undo.Players, undo.SkipLog, conn, tx));

            IsDrawStrengthRound = undo.IsStrengthRound;
            _undo = null;
        }

        private (bool Compensate, int Retro) SaveRoundStart(List<Matches> matches, List<Player> skippedPlayers, int newRoundId,
            Microsoft.Data.Sqlite.SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx)
        {
            DatabaseService.UpdateActualRoundId(newRoundId, conn, tx);

            foreach (Player player in skippedPlayers)
                DatabaseService.SetSkippedCountOfPlayer(player.Id, conn, tx);

            DatabaseService.SaveRoundWithMatches(matches, newRoundId, IsDrawStrengthRound, conn, tx);
            DatabaseService.SavePlayedTogetherFromMatches(matches, newRoundId, conn, tx);
            DatabaseService.SavePlayedAgainstFromMatches(matches, newRoundId, conn, tx);
            DatabaseService.UpdatePlayCountOfPlayers(matches, conn, tx);

            // Bei ungerader Spielerzahl kommen in einem Turnier nicht alle gleich oft zum Aussetzen dran,
            // deshalb zählt Aussetzen dann wie ein Unentschieden. Bei gerader Zahl bleibt es ohne Punkte.
            // Ändert sich die Spielerzahl mitten im Turnier (jemand scheidet aus), soll trotzdem für alle dasselbe
            // gelten: Sobald einmal Punkte fürs Aussetzen vergeben wurden, bleibt es für den Rest des Turniers dabei,
            // und wer vorher ohne Punkte ausgesetzt hat, bekommt sie nachträglich.
            int playersInRound = matches.Count * RoundPlanner.PlayersPerCourt + skippedPlayers.Count;
            bool compensate = skippedPlayers.Count > 0
                              && (playersInRound % 2 != 0 || DatabaseService.HasCompensatedSkips(conn, tx));

            int retro = 0;

            if (compensate)
            {
                retro = DatabaseService.CompensateOpenSkips(conn, tx);
                DatabaseService.AddSkipCompensation(skippedPlayers, conn, tx);
            }

            DatabaseService.LogSkips(newRoundId, skippedPlayers, compensate, conn, tx);

            return (compensate, retro);
        }

        /// <summary>
        /// Ergebnis eines Feldes setzen bzw. ändern, inkl. Rücknahme der Punkte/Stärke eines vorherigen Ergebnisses
        /// (vorher: SetPointForPlayer + GetPlayerOfaTeam + SetWinnerTeam).
        /// </summary>
        public void SetResult(int roundId, int courtId, Matches match, MatchResult result)
        {
            if (result == MatchResult.None)
                throw new ArgumentException("Ergebnis muss gesetzt sein.", nameof(result));

            bool bothEqual = result == MatchResult.Draw;
            int winnerTeamId = result switch
            {
                MatchResult.TeamA => match.TeamA.Id,
                MatchResult.TeamB => match.TeamB.Id,
                _ => 0
            };

            // alles in einer Transaktion: Punkte, Stärke und Sieger werden ganz oder gar nicht gespeichert
            DatabaseService.RunInTransaction((conn, tx) =>
            {
                MatchResult oldResult = FromDbValue(DatabaseService.GetWinnerTeam(roundId, courtId, conn, tx));

                if (oldResult != MatchResult.None)
                {
                    bool oldBothEqual = oldResult == MatchResult.Draw;

                    // Punkte des bisherigen Ergebnisses zurücknehmen
                    foreach (Player player in GetPlayersOfResult(match, oldResult))
                        DatabaseService.RemovePointsForPlayer(player, oldBothEqual, conn, tx);

                    // bei Unentschieden wurde die Stärke nicht verändert → nichts zurückzusetzen
                    if (!oldBothEqual)
                    {
                        var appliedChanges = DatabaseService.GetStrengthChanges(roundId, courtId, conn, tx);
                        if (appliedChanges != null)
                        {
                            // exakt die beim Setzen angewendeten Änderungen zurücknehmen (korrekt auch an den Grenzen 1/50)
                            DatabaseService.RevertStrengthChanges(appliedChanges, conn, tx);
                        }
                        else
                        {
                            // Fallback für Ergebnisse ohne gespeicherte Änderungen (z. B. aus der WinForms-Version)
                            int oldWinnerTeamId = oldResult == MatchResult.TeamA ? match.TeamA.Id : match.TeamB.Id;
                            DatabaseService.ResetStrengthsOfPlayers(oldWinnerTeamId, match, conn, tx);
                        }
                    }
                }

                DatabaseService.SetPointsForPlayer(match, winnerTeamId, bothEqual, conn, tx);
                var newChanges = DatabaseService.SetStrengthForPlayer(match, winnerTeamId, bothEqual, conn, tx);
                DatabaseService.SetWinnerTeam(roundId, courtId, ToDbValue(result), conn, tx);
                DatabaseService.SetStrengthChanges(roundId, courtId, newChanges, conn, tx);
            });

            match.WinnerTeamId = bothEqual ? Matches.DrawWinnerTeamId : winnerTeamId;
        }

        /// <summary>Neues Turnier anlegen (vorher: FormAdmin.btnNewTourn_Click).</summary>
        public void CreateNewTournament(int numberOfRounds, int minutesPerRound, IEnumerable<int>? reactivatePlayerIds = null,
            int? pauseMinutes = null, int courts = RoundPlanner.DefaultCourts)
        {
            if (courts < 1 || courts > RoundPlanner.MaxCourts)
                throw new ArgumentException($"Bitte zwischen 1 und {RoundPlanner.MaxCourts} Feldern wählen.");

            DatabaseService.EnsureSchema();
            DatabaseService.StartNewTournament(numberOfRounds, minutesPerRound, reactivatePlayerIds ?? Enumerable.Empty<int>(), pauseMinutes, courts);

            // was nur im Speicher steht, gehört ebenfalls zum alten Turnier
            _undo = null;
            IsDrawStrengthRound = false;
            LastRetroCompensatedSkips = 0;
        }

        public int GetActivePlayerCount() => DatabaseService.GetCountOfActivePlayers();

        public HashSet<int> GetActivePlayerIds() => PlayerRepository.GetAll(false).Select(p => p.Id).ToHashSet();

        /// <summary>Pfad der zuletzt angelegten Sicherung (vor „Neues Turnier“), sonst null.</summary>
        public string? LastBackupPath { get; private set; }

        /// <summary>Sichert die Datenbank in den Ordner „Backups“ und liefert den Pfad der Kopie.</summary>
        public string BackupDatabase() => LastBackupPath = DatabaseService.BackupDatabase();

        /// <summary>Alle Turnier- und Spielerdaten, Musik-Einstellungen und Sicherungen löschen (siehe DatabaseService).</summary>
        /// <returns>Anzahl der gelöschten Sicherungsdateien.</returns>
        public int DeleteAllData()
        {
            int backups = DatabaseService.DeleteAllData();
            LastBackupPath = null;
            return backups;
        }

        public const int MinPlayers = RoundPlanner.PlayersPerCourt;
        public const int MaxPlayers = 30;

        /// <summary>Spieleranzahl muss zwischen 4 und 30 liegen (gerade oder ungerade).</summary>
        public static bool IsValidPlayerCount(int countOfPlayers) =>
            countOfPlayers >= MinPlayers && countOfPlayers <= MaxPlayers;

        /// <summary>
        /// So viele Runden braucht es, bis jeder mindestens einmal gespielt und – falls jemand aussetzen muss –
        /// mindestens einmal ausgesetzt hat. Bei vielen Feldern entscheidet das Aussetzen (z. B. 4 Felder, 17 Spieler:
        /// 17 Runden), bei wenigen Feldern das Spielen (z. B. 2 Felder, 24 Spieler: 8 spielen je Runde, also 3 Runden).
        /// </summary>
        public static int CalculateMinRounds(int countOfPlayers, int courts = RoundPlanner.DefaultCourts)
        {
            courts = RoundPlanner.CourtsInUse(countOfPlayers, courts);
            int playingPerRound = courts * RoundPlanner.PlayersPerCourt;
            int skippedPerRound = countOfPlayers - playingPerRound;

            int untilAllPlayed = (int)Math.Ceiling(countOfPlayers / (double)playingPerRound);
            int untilAllSkipped = skippedPerRound <= 0 ? 1 : (int)Math.Ceiling(countOfPlayers / (double)skippedPerRound);
            return Math.Max(untilAllPlayed, untilAllSkipped);
        }

        /// <summary>Eine sinnvolle Rundenzahl und wie oft jeder Spieler dabei aussetzt.</summary>
        /// <param name="MinSkips">So oft setzt jeder mindestens aus.</param>
        /// <param name="PlayersWithExtraSkip">So viele Spieler setzen einmal mehr aus (0 = alle gleich oft).</param>
        public sealed record RoundSuggestion(int Rounds, int Players, int MinSkips, int PlayersWithExtraSkip)
        {
            public bool IsFair => PlayersWithExtraSkip == 0;
        }

        /// <summary>Mehr Runden werden nicht vorgeschlagen (ein Abend reicht dafür nicht).</summary>
        public const int MaxSuggestedRounds = 20;

        /// <summary>
        /// Sinnvolle Rundenzahlen für die Spieleranzahl: Vielfache der Mindestrundenzahl (jeder spielt und setzt mindestens 1×, 2×, 3× aus)
        /// und – wenn erreichbar – die Rundenzahl, bei der alle genau gleich oft aussetzen. Setzt niemand aus,
        /// ganze Blöcke bis zur nächsten Stärkerunde. Höchstens <see cref="MaxSuggestedRounds"/> Runden; bleiben
        /// dadurch weniger als drei Vorschläge, kommen übliche kürzere Turniere dazu (dann setzt nicht jeder aus).
        /// Leer bei ungültiger Spieleranzahl.
        /// </summary>
        public static List<RoundSuggestion> SuggestRounds(int countOfPlayers, int maxSuggestions = 4,
            int courts = RoundPlanner.DefaultCourts)
        {
            if (!IsValidPlayerCount(countOfPlayers))
                return new List<RoundSuggestion>();

            int maxCourts = courts;
            courts = RoundPlanner.CourtsInUse(countOfPlayers, courts);
            int skippedPerRound = countOfPlayers - courts * RoundPlanner.PlayersPerCourt;

            var rounds = new SortedSet<int>();
            if (skippedPerRound == 0)
            {
                for (int k = 1; k <= maxSuggestions; k++)
                    rounds.Add(k * RoundPlanner.StrengthRoundInterval);
            }
            else
            {
                int min = CalculateMinRounds(countOfPlayers, maxCourts);
                for (int k = 1; k <= 3; k++)
                    rounds.Add(k * min);

                // alle setzen genau gleich oft aus
                int fair = countOfPlayers / Gcd(countOfPlayers, skippedPerRound);
                if (fair <= 3 * min)
                    rounds.Add(fair);

                rounds.RemoveWhere(r => r > MaxSuggestedRounds);
                foreach (int usual in new[] { 8, 10, 12 })
                    if (rounds.Count < 3)
                        rounds.Add(usual);
            }

            return rounds.Where(r => r is >= 1 and <= MaxSuggestedRounds)
                         .Take(maxSuggestions)
                         .Select(r => new RoundSuggestion(r, countOfPlayers,
                             r * skippedPerRound / countOfPlayers, r * skippedPerRound % countOfPlayers))
                         .ToList();
        }

        private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);

        /// <summary>Mindestanzahl Runden für die aktuelle Spieleranzahl, oder null bei ungültiger Anzahl.</summary>
        public int? GetMinRounds(int countOfPlayers, int courts = RoundPlanner.DefaultCourts) =>
            IsValidPlayerCount(countOfPlayers) ? CalculateMinRounds(countOfPlayers, courts) : null;

        // ---------------------------------------------------------------- Stechen um die Plätze 1–3

        /// <summary>
        /// Ermittelt aus der aktuellen Punktetabelle, welche Plätze feststehen und wer um welche Plätze spielen muss,
        /// und erstellt den Spielplan dazu (noch nicht gespeichert). Regeln siehe <see cref="PlayoffPlanner"/>.
        /// </summary>
        public PlayoffPreview PreparePlayoff()
        {
            List<Player> players = PlayerRepository.GetAll(false);
            PodiumStanding standing = PlayoffPlanner.FindPodiumTies(players);

            var contenderIds = standing.TieGroups.SelectMany(g => g.Players).Select(p => p.Id).ToHashSet();
            var fillers = players.Where(p => !contenderIds.Contains(p.Id)).ToList();

            return new PlayoffPreview(standing, PlayoffPlanner.PlanPlayoff(standing.TieGroups, fillers, GetCourts()));
        }

        public void SavePlayoff(List<PlayoffMatch> matches, int minutes)
        {
            if (minutes < 1 || minutes > 60)
                throw new ArgumentException("Bitte eine Zeit zwischen 1 und 60 Minuten eintragen.");

            DatabaseService.SavePlayoff(matches, minutes);
        }

        /// <summary>Gespeichertes Stechen laden (leer, wenn es keines gibt).</summary>
        public PlayoffSnapshot LoadPlayoff()
        {
            var playersById = PlayerRepository.GetAll(true).ToDictionary(p => p.Id);
            var (matches, started, minutes) = DatabaseService.LoadPlayoff(playersById);
            return new PlayoffSnapshot(matches, started, minutes);
        }

        public void StartPlayoffRound(int round) => DatabaseService.SetPlayoffRoundStarted(round);

        /// <summary>Spielpunkte eines Stechspiels eintragen. Gleichstand zählt als Unentschieden.</summary>
        public void SetPlayoffScore(PlayoffMatch match, int scoreA, int scoreB)
        {
            if (scoreA < 0 || scoreB < 0)
                throw new ArgumentException("Spielpunkte dürfen nicht negativ sein.");

            DatabaseService.SetPlayoffScore(match.Id, scoreA, scoreB);
            match.ScoreA = scoreA;
            match.ScoreB = scoreB;
        }

        public void DiscardPlayoff() => DatabaseService.ClearPlayoff();

        /// <summary>Aktuelle Rangfolge der Plätze, die das Podium berühren, inkl. der Ergebnisse eines Stechens.</summary>
        public PodiumResult GetPodium()
        {
            List<Player> players = PlayerRepository.GetAll(false);
            List<PlayoffMatch> matches = LoadPlayoff().Matches;
            PodiumStanding standing = PlayoffPlanner.FindPodiumTies(players);

            var stats = standing.TieGroups
                .SelectMany(g => PlayoffPlanner.StatsOf(g, matches))
                .Where(s => s.Played > 0)
                .ToList();

            return new PodiumResult(PlayoffPlanner.GetPodium(players, matches), stats, matches.Any(m => !m.IsFinished));
        }

        public static MatchResult ResultOf(Matches match)
        {
            if (match.WinnerTeamId == null) return MatchResult.None;
            if (match.WinnerTeamId == Matches.DrawWinnerTeamId) return MatchResult.Draw;
            if (match.WinnerTeamId == match.TeamA.Id) return MatchResult.TeamA;
            if (match.WinnerTeamId == match.TeamB.Id) return MatchResult.TeamB;
            return MatchResult.None;
        }

        private static List<Player> GetPlayersOfResult(Matches match, MatchResult result) => result switch
        {
            MatchResult.TeamA => new() { match.TeamA.PlayerA, match.TeamA.PlayerB },
            MatchResult.TeamB => new() { match.TeamB.PlayerA, match.TeamB.PlayerB },
            MatchResult.Draw => new() { match.TeamA.PlayerA, match.TeamA.PlayerB, match.TeamB.PlayerA, match.TeamB.PlayerB },
            _ => new()
        };

        private static string ToDbValue(MatchResult result) => result switch
        {
            MatchResult.TeamA => "TeamA",
            MatchResult.TeamB => "TeamB",
            MatchResult.Draw => "Both",
            _ => throw new ArgumentOutOfRangeException(nameof(result))
        };

        private static MatchResult FromDbValue(string? value) => value switch
        {
            "TeamA" => MatchResult.TeamA,
            "TeamB" => MatchResult.TeamB,
            "Both" => MatchResult.Draw,
            _ => MatchResult.None
        };
    }
}
