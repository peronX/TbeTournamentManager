using TbeTournamentManager.Wpf.Domain.Models;

namespace TbeTournamentManager.Wpf.Domain.Services
{
    /// <summary>Zwei Spieler standen in einer Runde zusammen (als Partner oder als Gegner) auf dem Feld.</summary>
    public readonly record struct PairMeeting(int PlayerAId, int PlayerBId, int Round);

    /// <summary>Bisheriger Turnierverlauf, soweit er für die Auslosung gebraucht wird.</summary>
    public sealed class RoundHistory
    {
        /// <summary>Wer mit wem in welcher Runde ein Team gebildet hat.</summary>
        public List<PairMeeting> Partners { get; init; } = new();

        /// <summary>Wer gegen wen in welcher Runde gespielt hat.</summary>
        public List<PairMeeting> Opponents { get; init; } = new();

        /// <summary>Nummer der zuletzt gespielten Runde (0 = noch keine).</summary>
        public int LastRound { get; init; }

        /// <summary>Nummer der letzten Stärkerunde (0 = noch keine).</summary>
        public int LastStrengthRound { get; init; }

        /// <summary>Geplante Rundenzahl des Turniers (0 = unbekannt).</summary>
        public int TotalRounds { get; init; }
    }

    public sealed record RoundPlan(List<Matches> Matches, List<Player> SkippedPlayers, bool IsStrengthRound);

    /// <summary>
    /// Auslosung einer Runde. Die Vorgaben nach absteigender Priorität:
    ///
    ///   1. Durchmischen: möglichst nie wieder derselbe Partner / dieselben Gegner. Wiederholungen werden gezählt,
    ///      d. h. wenn sie unvermeidbar werden, trifft es die Paarung, die bisher am seltensten vorkam;
    ///      eine Wiederholung direkt aus der Vorrunde zählt doppelt.
    ///   2. Ausgeglichene Spiele: die Stärkesummen der beiden Teams eines Feldes liegen möglichst nah beieinander.
    ///      Solange es ausgeglichene Auslosungen ohne Wiederbegegnung gibt, wird eine davon genommen. Eine
    ///      Wiederbegegnung wird erst in Kauf genommen, wenn die Stärken sonst zu weit auseinander liefen
    ///      (siehe <see cref="MixingWeight"/>).
    ///   3. Aussetzen: niemand setzt zweimal hintereinander aus und es setzt erst wieder jemand aus,
    ///      wenn alle einmal ausgesetzt haben (wird vor der Auslosung festgelegt, siehe <see cref="SelectSkippedPlayers"/>).
    ///   4. Stärkerunde: jede 4. Runde (ersatzweise die 5., 6. …) spielen die Stärksten gegen die Stärksten und die
    ///      Schwächsten gegen die Schwächsten – aber nur, wenn dadurch keine Partner-/Gegner-Wiederholung entsteht,
    ///      die eine normale Runde vermieden hätte. Auch in der Stärkerunde sind die Teams eines Feldes ausgeglichen:
    ///      Ein Feld mit mehr als <see cref="StrengthRoundMaxImbalance"/> Punkten Unterschied wiegt so schwer wie
    ///      eine Wiederbegegnung (sonst landeten z. B. die zwei Stärksten zusammen in einem Team).
    ///
    /// Zusätzlich (Pflicht, geht allem anderen vor): Nehmen mindestens 4 Damen teil, wird einmal im Turnier eine reine
    /// Damenpartie gespielt (2 Damen gegen 2 Damen, nach Stärke möglichst ausgeglichen aufgeteilt) – und zwar ab
    /// Runde <see cref="LadiesMatchRound"/> (bei kürzeren Turnieren in der letzten Runde) in der ersten Runde, in der
    /// 4 Damen gleichzeitig spielen können. Bis dahin werden die Damen möglichst nicht auf dasselbe Feld gelost,
    /// damit die Damenpartie keine Wiederbegegnung ist.
    ///
    /// Die Klasse ist frei von Datenbank- und UI-Zugriffen und damit testbar/simulierbar.
    /// </summary>
    public static class RoundPlanner
    {
        /// <summary>So viele Felder lassen sich höchstens einstellen.</summary>
        public const int MaxCourts = 6;

        /// <summary>Feldzahl, wenn nichts eingestellt ist (alte Turniere).</summary>
        public const int DefaultCourts = 4;

        /// <summary>Eingestellte Feldzahl auf 1 bis <see cref="MaxCourts"/> begrenzen.</summary>
        public static int ClampCourts(int courts) => Math.Clamp(courts, 1, MaxCourts);

        /// <summary>Tatsächlich belegte Felder: höchstens die eingestellten, und nur so viele, wie Spieler da sind.</summary>
        public static int CourtsInUse(int players, int courts) => Math.Min(ClampCourts(courts), players / PlayersPerCourt);
        public const int PlayersPerCourt = 4;

        /// <summary>Frühestens so viele Runden nach der letzten Stärkerunde wird wieder eine versucht.</summary>
        public const int StrengthRoundInterval = 4;

        /// <summary>Ab dieser Runde wird die Pflicht-Damenpartie angesetzt (fällt mit der ersten Stärkerunde zusammen).</summary>
        public const int LadiesMatchRound = 4;

        /// <summary>
        /// Wie weit eine Stärkerunde von der idealen Sortierung (Top 4 auf Feld 1, die nächsten 4 auf Feld 2, …)
        /// abweichen darf: 0 = nur ideal, 1 = so durchmischt wie eine zufällige Runde.
        /// </summary>
        public const double StrengthRoundTolerance = 0.5;

        /// <summary>
        /// Stärkerunde: Bis zu diesem Unterschied der Teamstärken gilt ein Feld als ausgeglichen. Darüber zählt jeder
        /// weitere Punkt quadratisch und wird gegen Wiederbegegnungen abgewogen wie bei einer normalen Runde
        /// (siehe <see cref="MixingWeight"/>).
        /// </summary>
        public const int StrengthRoundMaxImbalance = 8;

        // Gewichte der Durchmisch-Regel (Priorität 1), jeweils pro früherer Begegnung des Paares
        private const int SamePartnerWeight = 12;     // wieder derselbe Partner
        private const int SameOpponentWeight = 3;     // wieder derselbe Gegner
        private const int RoleChangeWeight = 2;       // früher Partner, jetzt Gegner (oder umgekehrt)

        // Zuschläge innerhalb der Balance-Regel (Priorität 2)
        private const int FemaleTeamPenalty = 150;          // reines Damen-Team (Damen sollen mit einem Herrn spielen)
        private const int FemaleVsOtherPenalty = 10_000;    // reines Damen-Team gegen ein Team mit Herr

        /// <summary>
        /// Vorrang des Durchmischens (Priorität 1) vor der Balance (Priorität 2). Die Balance eines Feldes zählt mit
        /// dem Quadrat des Stärkeunterschieds, eine Wiederbegegnung mit Gewicht × MixingWeight.
        /// Mit 20 gilt: derselbe Gegner noch einmal wird erst akzeptiert, wenn das Spiel sonst um ca. 8 Stärkepunkte
        /// unausgeglichener wäre (3 × 20 = 60 ≈ 8²), derselbe Partner erst ab ca. 15 Punkten (12 × 20 = 240 ≈ 15²),
        /// ein früherer Partner als Gegner (oder umgekehrt) ab ca. 6 Punkten (2 × 20 = 40 ≈ 6²).
        /// Größerer Wert = strengeres Durchmischen, dafür in späten Runden unausgeglichenere Spiele.
        /// </summary>
        public const int MixingWeight = 20;

        private const int Restarts = 400;

        public static RoundPlan PlanRound(IReadOnlyList<Player> activePlayers, RoundHistory history, int newRound, Random? rng = null,
            int maxCourts = DefaultCourts)
        {
            rng ??= new Random();

            int courts = CourtsInUse(activePlayers.Count, maxCourts);
            if (courts == 0)
                return new RoundPlan(new List<Matches>(), activePlayers.ToList(), false);

            // Pflicht-Damenpartie noch offen?
            bool ladiesMatchPending = activePlayers.Count(IsFemale) >= PlayersPerCourt
                                      && !HasLadiesMatchBeenPlayed(activePlayers, history);

            int ladiesMatchRound = history.TotalRounds > 0 ? Math.Min(LadiesMatchRound, history.TotalRounds) : LadiesMatchRound;
            bool ladiesMatchDue = ladiesMatchPending && newRound >= ladiesMatchRound;

            // In der Runde der Damenpartie setzen Damen zuletzt aus. In der Runde davor setzen sie möglichst alle
            // gemeinsam aus (wer aussetzt, spielt in der nächsten Runde sicher). Sonst – und in den Runden davor –
            // bleiben sie im gleichen Takt: Sie setzen gemeinsam aus oder spielen gemeinsam, je nachdem, was die
            // Mehrheit von ihnen ohnehin täte. Alles jeweils nur unter Spielern, die sonst gleich dran wären (siehe
            // SelectSkippedPlayers). Der gleiche Takt ist bei wenigen Feldern wichtig: Setzt die Hälfte aus, wechseln
            // sich die Spieler streng ab, und Damen in verschiedenen Hälften kämen sonst nie gleichzeitig aufs Feld.
            int playerSlots = courts * PlayersPerCourt;
            List<Player>? skipped = null;
            if (ladiesMatchPending && !ladiesMatchDue && newRound == ladiesMatchRound - 1)
            {
                var together = SelectSkippedPlayers(activePlayers, history, playerSlots, rng, -1);
                if (together.Count(IsFemale) == activePlayers.Count(IsFemale))
                    skipped = together;
            }

            int ladiesSkipOrder = !ladiesMatchPending ? 0
                                : ladiesMatchDue ? 1
                                : LadiesMajoritySkips(activePlayers, history, playerSlots, rng) ? -1 : 1;

            skipped ??= SelectSkippedPlayers(activePlayers, history, playerSlots, rng, ladiesSkipOrder);

            // Damenpartie fällig, aber die gerechte Aussetzer-Reihenfolge lässt keine 4 Damen gleichzeitig spielen
            // (z. B. bei wenigen Feldern, wenn die Hälfte aussetzt und die Damen in verschiedenen Hälften sind):
            // dann die Damen möglichst gemeinsam aussetzen lassen – in der nächsten Runde spielen sie dann zusammen.
            if (ladiesMatchDue && activePlayers.Count(IsFemale) - skipped.Count(IsFemale) < PlayersPerCourt)
            {
                skipped = SelectSkippedPlayers(activePlayers, history, playerSlots, rng, -1);
                ladiesMatchDue = activePlayers.Count(IsFemale) - skipped.Count(IsFemale) >= PlayersPerCourt;
            }

            var skippedIds = skipped.Select(p => p.Id).ToHashSet();
            var playing = activePlayers.Where(p => !skippedIds.Contains(p.Id)).ToList();

            var ctx = new Context(playing, history);

            // Damenpartie spielen, sobald sie fällig ist und 4 Damen gleichzeitig auf dem Feld stehen können;
            // vorher die Damen möglichst auf verschiedene Felder verteilen
            if (ladiesMatchDue)
                ctx.FixLadiesCourt();
            else if (ladiesMatchPending)
                ctx.KeepLadiesApart = true;

            // Normale Runde: Priorität 1 (Durchmischen), dann Priorität 2 (Balance)
            var normal = ctx.Search(Mode.Normal, courts, rng);

            // Priorität 4: Stärkerunde, falls fällig und ohne Verstoß gegen Priorität 1 möglich
            bool strengthDue = newRound - history.LastStrengthRound >= StrengthRoundInterval;
            if (strengthDue)
            {
                var strength = ctx.Search(Mode.Strength, courts, rng);

                bool keepsMixing = strength.Cost.Hard <= normal.Cost.Hard;
                bool sortedEnough = strength.Cost.Tier <= ctx.MaxAllowedTier(courts);

                if (keepsMixing && sortedEnough)
                    return new RoundPlan(ctx.BuildMatches(strength.Slots, courts, orderByStrength: true), skipped, true);
            }

            return new RoundPlan(ctx.BuildMatches(normal.Slots, courts, orderByStrength: false), skipped, false);
        }

        /// <summary>
        /// Priorität 3: Wer setzt aus? Der Reihe nach:
        ///   1. nie jemand, der in der Vorrunde ausgesetzt hat,
        ///   2. wer bisher am seltensten ausgesetzt hat (= die meisten Spiele hat),
        ///   3. wer im laufenden Durchgang noch nicht ausgesetzt hat (SkippedTime == 0),
        ///   4. nur unter danach Gleichen: Damen zuerst (<paramref name="ladiesSkipOrder"/> = -1, Runde vor der
        ///      Damenpartie) bzw. zuletzt (+1, Runde der Damenpartie), damit dann 4 Damen spielen können,
        ///   5. Zufall.
        /// Weil Punkt 2 vor allem anderen außer Punkt 1 steht, setzt nie ein Spieler zweimal öfter aus als ein anderer:
        /// Es wird immer zuerst aus der Gruppe mit den wenigsten Aussetzern genommen.
        /// </summary>
        public static List<Player> SelectSkippedPlayers(IReadOnlyList<Player> activePlayers, RoundHistory history, int playerSlots, Random rng,
            int ladiesSkipOrder = 0)
        {
            int needSkip = activePlayers.Count - playerSlots;
            if (needSkip <= 0)
                return new List<Player>();

            var playedLastRound = new HashSet<int>();
            foreach (var m in history.Partners.Where(m => m.Round == history.LastRound))
            {
                playedLastRound.Add(m.PlayerAId);
                playedLastRound.Add(m.PlayerBId);
            }

            bool SkippedLastRound(Player p) => history.LastRound > 0 && playedLastRound.Count > 0 && !playedLastRound.Contains(p.Id);

            return activePlayers
                .Select(p => (Player: p, Tie: rng.Next()))
                .OrderBy(x => SkippedLastRound(x.Player) ? 1 : 0)
                .ThenByDescending(x => x.Player.PlayedMatches ?? 0)
                .ThenBy(x => x.Player.SkippedTime > 0 ? 1 : 0)
                .ThenBy(x => IsFemale(x.Player) ? ladiesSkipOrder : 0)
                .ThenBy(x => x.Tie)
                .Take(needSkip)
                .Select(x => x.Player)
                .ToList();
        }

        private static bool IsFemale(Player p) => p.Gender == "F";

        /// <summary>Würde ohne Vorgabe mehr als die Hälfte der Damen aussetzen?</summary>
        private static bool LadiesMajoritySkips(IReadOnlyList<Player> activePlayers, RoundHistory history, int playerSlots, Random rng)
        {
            var natural = SelectSkippedPlayers(activePlayers, history, playerSlots, rng);
            return natural.Count(IsFemale) * 2 > activePlayers.Count(IsFemale);
        }

        /// <summary>
        /// Wurde in diesem Turnier schon eine reine Damenpartie gespielt (Damen-Team gegen Damen-Team)?
        /// Wird aus dem Verlauf abgelesen, es muss also nichts zusätzlich gespeichert werden.
        /// </summary>
        public static bool HasLadiesMatchBeenPlayed(IReadOnlyList<Player> activePlayers, RoundHistory history)
        {
            var women = activePlayers.Where(IsFemale).Select(p => p.Id).ToHashSet();

            var ladiesTeams = history.Partners
                .Where(m => women.Contains(m.PlayerAId) && women.Contains(m.PlayerBId))
                .ToList();

            var opponents = history.Opponents
                .Select(m => (Math.Min(m.PlayerAId, m.PlayerBId), Math.Max(m.PlayerAId, m.PlayerBId), m.Round))
                .ToHashSet();

            for (int i = 0; i < ladiesTeams.Count; i++)
                for (int j = i + 1; j < ladiesTeams.Count; j++)
                {
                    var a = ladiesTeams[i];
                    var b = ladiesTeams[j];

                    if (a.Round == b.Round &&
                        opponents.Contains((Math.Min(a.PlayerAId, b.PlayerAId), Math.Max(a.PlayerAId, b.PlayerAId), a.Round)))
                        return true;
                }

            return false;
        }

        private enum Mode { Normal, Strength }

        /// <summary>Kosten einer Auslosung, aufgeteilt nach den einzelnen Vorgaben (kleiner = besser).</summary>
        /// <param name="Excess">Stärkerunde: quadrierter Teil des Stärkeunterschieds über <see cref="StrengthRoundMaxImbalance"/>,
        /// plus <see cref="FemaleVsOtherPenalty"/> für ein reines Damen-Team gegen ein Team mit Herr.</param>
        private readonly record struct Cost(long Hard, long Soft, long Tier, long Balance, long Excess)
        {
            public static Cost operator +(Cost a, Cost b) =>
                new(a.Hard + b.Hard, a.Soft + b.Soft, a.Tier + b.Tier, a.Balance + b.Balance, a.Excess + b.Excess);
            public static Cost operator -(Cost a, Cost b) =>
                new(a.Hard - b.Hard, a.Soft - b.Soft, a.Tier - b.Tier, a.Balance - b.Balance, a.Excess - b.Excess);

            /// <summary>Streng nach Priorität vergleichbar machen.</summary>
            public (long, long, long, long) Key(Mode mode) => mode == Mode.Normal
                ? ((Hard + Soft) * MixingWeight + Balance, 0, 0, 0)   // 1. Durchmischen, 2. Balance (abgewogen)
                : (Hard * MixingWeight + Excess, Tier, Balance, Soft);   // 1. keine Wiederholungen und keine
                                                                         //    unausgeglichenen Felder, 4. nach Stärke
                                                                         //    sortiert, 2. Balance
        }

        private sealed class Context
        {
            private readonly List<Player> _players;
            private readonly int _n;
            private readonly int[] _strength;
            private readonly bool[] _female;

            // Pflicht-Damenpartie: diese 4 Spielerinnen bleiben zusammen auf einem Feld (null = keine)
            private int[]? _ladiesCourt;

            /// <summary>Vor der Pflicht-Damenpartie: zwei Damen auf demselben Feld zählen wie eine Wiederbegegnung.</summary>
            public bool KeepLadiesApart { get; set; }

            // Kosten je Spielerpaar, einmal vorberechnet
            private readonly int[,] _partnerHard, _partnerSoft, _opponentHard, _opponentSoft;

            public Context(List<Player> players, RoundHistory history)
            {
                _players = players;
                _n = players.Count;
                _strength = players.Select(p => p.Strength).ToArray();
                _female = players.Select(p => p.Gender == "F").ToArray();

                var index = new Dictionary<int, int>();
                for (int i = 0; i < _n; i++)
                    index[players[i].Id] = i;

                // gewichtete Anzahl früherer Begegnungen (Vorrunde zählt doppelt)
                var together = new int[_n, _n];
                var against = new int[_n, _n];
                Count(history.Partners, together);
                Count(history.Opponents, against);

                _partnerHard = new int[_n, _n];
                _partnerSoft = new int[_n, _n];
                _opponentHard = new int[_n, _n];
                _opponentSoft = new int[_n, _n];

                for (int i = 0; i < _n; i++)
                    for (int j = 0; j < _n; j++)
                    {
                        _partnerHard[i, j] = SamePartnerWeight * together[i, j];
                        _partnerSoft[i, j] = RoleChangeWeight * against[i, j];
                        _opponentHard[i, j] = SameOpponentWeight * against[i, j];
                        _opponentSoft[i, j] = RoleChangeWeight * together[i, j];
                    }

                void Count(List<PairMeeting> meetings, int[,] target)
                {
                    foreach (var m in meetings)
                    {
                        if (!index.TryGetValue(m.PlayerAId, out int a) || !index.TryGetValue(m.PlayerBId, out int b))
                            continue;

                        int weight = m.Round == history.LastRound ? 2 : 1;
                        target[a, b] += weight;
                        target[b, a] += weight;
                    }
                }
            }

            /// <summary>Kosten eines Feldes: Team (a, b) gegen Team (c, d).</summary>
            private Cost CourtCost(int a, int b, int c, int d)
            {
                long hard = _partnerHard[a, b] + _partnerHard[c, d]
                          + _opponentHard[a, c] + _opponentHard[a, d] + _opponentHard[b, c] + _opponentHard[b, d];

                long soft = _partnerSoft[a, b] + _partnerSoft[c, d]
                          + _opponentSoft[a, c] + _opponentSoft[a, d] + _opponentSoft[b, c] + _opponentSoft[b, d];

                if (KeepLadiesApart)
                {
                    int ladies = (_female[a] ? 1 : 0) + (_female[b] ? 1 : 0) + (_female[c] ? 1 : 0) + (_female[d] ? 1 : 0);
                    soft += RoleChangeWeight * (ladies * (ladies - 1) / 2);
                }

                int sa = _strength[a], sb = _strength[b], sc = _strength[c], sd = _strength[d];

                // wie weit liegen die vier Spieler des Feldes in der Stärke auseinander
                long tier = Math.Abs(sa - sb) + Math.Abs(sa - sc) + Math.Abs(sa - sd)
                          + Math.Abs(sb - sc) + Math.Abs(sb - sd) + Math.Abs(sc - sd);

                long diff = Math.Abs(sa + sb - sc - sd);
                long balance = diff * diff;

                bool femaleTeamA = _female[a] && _female[b];
                bool femaleTeamB = _female[c] && _female[d];
                if (femaleTeamA) balance += FemaleTeamPenalty;
                if (femaleTeamB) balance += FemaleTeamPenalty;
                if (femaleTeamA != femaleTeamB) balance += FemaleVsOtherPenalty;

                long over = Math.Max(0, diff - StrengthRoundMaxImbalance);

                // Stärkerunde: ein reines Damen-Team gegen ein Team mit Herr zählt wie ein unausgeglichenes Feld und
                // geht damit der Sortierung nach Stärke vor (sonst landen die schwächsten Damen zu dritt auf einem Feld)
                long excess = over * over + (femaleTeamA != femaleTeamB ? FemaleVsOtherPenalty : 0);

                return new Cost(hard, soft, tier, balance, excess);
            }

            /// <summary>
            /// Legt die 4 Damen für die Pflicht-Damenpartie fest. Bei mehr als 4 spielenden Damen die Vierergruppe,
            /// die sich am ausgeglichensten (und mit den wenigsten Wiederbegegnungen) in zwei Teams aufteilen lässt.
            /// Die Aufteilung in die beiden Teams übernimmt danach die normale Suche.
            /// </summary>
            public bool FixLadiesCourt()
            {
                var women = Enumerable.Range(0, _n).Where(i => _female[i]).ToArray();
                if (women.Length < PlayersPerCourt)
                    return false;

                int[]? best = null;
                (long, long, long, long) bestKey = default;

                for (int a = 0; a < women.Length; a++)
                    for (int b = a + 1; b < women.Length; b++)
                        for (int c = b + 1; c < women.Length; c++)
                            for (int d = c + 1; d < women.Length; d++)
                            {
                                int w0 = women[a], w1 = women[b], w2 = women[c], w3 = women[d];

                                // die 3 möglichen Aufteilungen in zwei Teams
                                foreach (var cost in new[] { CourtCost(w0, w1, w2, w3), CourtCost(w0, w2, w1, w3), CourtCost(w0, w3, w1, w2) })
                                {
                                    var key = cost.Key(Mode.Normal);
                                    if (best == null || key.CompareTo(bestKey) < 0)
                                    {
                                        best = new[] { w0, w1, w2, w3 };
                                        bestKey = key;
                                    }
                                }
                            }

                _ladiesCourt = best;
                return true;
            }

            private Cost CourtCost(int[] slots, int court)
            {
                int o = court * PlayersPerCourt;
                return CourtCost(slots[o], slots[o + 1], slots[o + 2], slots[o + 3]);
            }

            /// <summary>
            /// Zufällige Startaufstellungen, jeweils durch Spielertausch verbessert, bis kein Tausch mehr hilft;
            /// die beste aller Aufstellungen gewinnt. Slots: je Feld 4 Plätze, (0,1) = Team A, (2,3) = Team B.
            /// </summary>
            public (int[] Slots, Cost Cost) Search(Mode mode, int courts, Random rng)
            {
                int m = courts * PlayersPerCourt;
                int[]? bestSlots = null;
                Cost bestCost = default;

                var byStrength = Enumerable.Range(0, _n).OrderByDescending(i => _strength[i]).ToArray();

                for (int restart = 0; restart < Restarts; restart++)
                {
                    int[] slots;
                    if (mode == Mode.Strength && restart % 2 == 0)
                    {
                        // von der idealen Sortierung aus starten, innerhalb der Felder gemischt
                        slots = (int[])byStrength.Clone();
                        for (int c = 0; c < courts; c++)
                            Shuffle(slots, c * PlayersPerCourt, PlayersPerCourt, rng);
                    }
                    else
                    {
                        slots = Enumerable.Range(0, _n).ToArray();
                        Shuffle(slots, 0, _n, rng);
                    }

                    // Pflicht-Damenpartie: die 4 Damen auf das letzte Feld setzen; getauscht wird dort nur untereinander
                    int free = m;
                    if (_ladiesCourt != null)
                    {
                        free = m - PlayersPerCourt;
                        var rest = slots.Where(p => !_ladiesCourt.Contains(p)).ToArray();
                        rest.CopyTo(slots, 0);
                        _ladiesCourt.CopyTo(slots, free);
                    }

                    var courtCosts = new Cost[courts];
                    Cost total = default;
                    for (int c = 0; c < courts; c++)
                    {
                        courtCosts[c] = CourtCost(slots, c);
                        total += courtCosts[c];
                    }

                    bool improved = true;
                    while (improved)
                    {
                        improved = false;

                        for (int i = 0; i < m; i++)
                            for (int j = i + 1; j < m; j++)
                            {
                                if (i / 2 == j / 2)
                                    continue; // gleiches Team → Tausch ändert nichts

                                if (i < free && j >= free)
                                    continue; // Damenpartie bleibt unter sich

                                int ci = i / PlayersPerCourt, cj = j / PlayersPerCourt;

                                (slots[i], slots[j]) = (slots[j], slots[i]);

                                Cost newI = CourtCost(slots, ci);
                                Cost newJ = ci == cj ? newI : CourtCost(slots, cj);
                                Cost candidate = ci == cj
                                    ? total - courtCosts[ci] + newI
                                    : total - courtCosts[ci] - courtCosts[cj] + newI + newJ;

                                if (candidate.Key(mode).CompareTo(total.Key(mode)) < 0)
                                {
                                    total = candidate;
                                    courtCosts[ci] = newI;
                                    courtCosts[cj] = newJ;
                                    improved = true;
                                }
                                else
                                {
                                    (slots[i], slots[j]) = (slots[j], slots[i]); // Tausch zurücknehmen
                                }
                            }
                    }

                    if (bestSlots == null || total.Key(mode).CompareTo(bestCost.Key(mode)) < 0)
                    {
                        bestSlots = slots;
                        bestCost = total;
                    }
                }

                return (bestSlots!, bestCost);
            }

            /// <summary>Größte Stärke-Streuung der Felder, bis zu der eine Runde noch als Stärkerunde gilt.</summary>
            public long MaxAllowedTier(int courts)
            {
                var sorted = _strength.OrderByDescending(s => s).ToArray();

                // ideal: nach Stärke sortiert in Viererblöcken
                long ideal = 0;
                for (int c = 0; c < courts; c++)
                    for (int i = 0; i < PlayersPerCourt; i++)
                        for (int j = i + 1; j < PlayersPerCourt; j++)
                            ideal += sorted[c * PlayersPerCourt + i] - sorted[c * PlayersPerCourt + j];

                // Erwartungswert bei rein zufälliger Feldverteilung
                long allPairs = 0;
                for (int i = 0; i < _n; i++)
                    for (int j = i + 1; j < _n; j++)
                        allPairs += sorted[i] - sorted[j];

                double pairsOnCourts = courts * 6.0;
                double pairsTotal = _n * (_n - 1) / 2.0;
                double random = allPairs * pairsOnCourts / pairsTotal;

                return (long)Math.Floor(ideal + StrengthRoundTolerance * (random - ideal));
            }

            public List<Matches> BuildMatches(int[] slots, int courts, bool orderByStrength)
            {
                var courtOrder = Enumerable.Range(0, courts);

                // Stärkerunde: stärkstes Feld zuerst
                if (orderByStrength)
                    courtOrder = courtOrder.OrderByDescending(c =>
                        Enumerable.Range(c * PlayersPerCourt, PlayersPerCourt).Sum(s => _strength[slots[s]]));

                var matches = new List<Matches>();
                int matchId = 1;
                int teamId = 1;

                foreach (int c in courtOrder.ToList())
                {
                    int o = c * PlayersPerCourt;

                    matches.Add(new Matches
                    {
                        Id = matchId++,
                        TeamA = new Team { Id = teamId++, PlayerA = _players[slots[o]], PlayerB = _players[slots[o + 1]] },
                        TeamB = new Team { Id = teamId++, PlayerA = _players[slots[o + 2]], PlayerB = _players[slots[o + 3]] },
                        WinnerTeamId = null
                    });
                }

                return matches;
            }

            private static void Shuffle(int[] array, int start, int length, Random rng)
            {
                for (int i = length - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    (array[start + i], array[start + j]) = (array[start + j], array[start + i]);
                }
            }
        }
    }
}
