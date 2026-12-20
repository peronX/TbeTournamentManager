using TbeTournamentManager.Wpf.Domain.Models;

namespace TbeTournamentManager.Wpf.Domain.Services
{
    /// <summary>Mehrere Spieler mit gleich vielen Schleifchen, die um die Plätze ab <see cref="StartPlace"/> spielen.</summary>
    public sealed record PodiumTieGroup(int StartPlace, List<Player> Players);

    /// <summary>Ein Platz in der Rangfolge. Geteilte Plätze haben dieselbe Platznummer.</summary>
    public sealed record PodiumPlace(int Place, Player Player, bool Shared);

    /// <summary>Stand der Plätze 1–3 vor dem Stechen: feststehende Plätze und auszuspielende Gruppen.</summary>
    public sealed record PodiumStanding(List<PodiumPlace> FixedPlaces, List<PodiumTieGroup> TieGroups);

    /// <summary>Bilanz eines punktgleichen Spielers im Stechen.</summary>
    public sealed record PlayoffStats(Player Player, int Wins, int Draws, int Played, int PointsFor, int PointsAgainst)
    {
        public int PointDifference => PointsFor - PointsAgainst;
        public int Losses => Played - Wins - Draws;

        /// <summary>Wertungspunkte im Stechen wie in den Runden: Sieg 2, Unentschieden 1, Niederlage 0.</summary>
        public int TablePoints => Wins * PlayoffPlanner.WinTablePoints + Draws * PlayoffPlanner.DrawTablePoints;
    }

    /// <summary>
    /// Stechen um die Plätze 1–3, immer im Doppel:
    ///   - Ausgespielt wird nur innerhalb einer Gruppe mit gleich vielen Schleifchen, die einen der Plätze 1–3 berührt.
    ///     Ein Platz, den ein Spieler allein hält, steht fest.
    ///   - Punktgleiche stehen sich gegenüber, jeder mit einem Auffüller als Partner. Auffüller werden so gewählt, dass
    ///     die Teams möglichst gleich stark sind.
    ///   - 2 Punktgleiche: 1 Spiel. 3 oder 4: jeder gegen jeden (3 Runden). Ab 5: eine Runde, jeder spielt ein Spiel.
    ///   - Unentschieden sind erlaubt. Wertung: Sieg 2, Unentschieden 1, Niederlage 0 Punkte.
    ///   - Reihenfolge: Punkte → Differenz der Spielpunkte → erzielte Spielpunkte → direkter Vergleich → geteilter Platz.
    ///
    /// Schleifchen und Stärke bleiben vom Stechen unberührt. Die Klasse ist frei von Datenbank- und UI-Zugriffen.
    /// </summary>
    public static class PlayoffPlanner
    {
        public const int PodiumPlaces = 3;

        /// <summary>Wertungspunkte im Stechen (wie die Schleifchen in den Runden).</summary>
        public const int WinTablePoints = 2;
        public const int DrawTablePoints = 1;

        /// <summary>Bis zu dieser Gruppengröße spielt jeder gegen jeden, darüber gibt es nur eine Runde.</summary>
        public const int RoundRobinMaxPlayers = 4;

        /// <summary>
        /// So viele Stärkepunkte Unausgeglichenheit werden in Kauf genommen, um einen Auffüller nicht
        /// noch einmal einzusetzen (damit die Partner über die Stechrunden wechseln).
        /// </summary>
        private const int FillerReusePenalty = 2;

        private static double PointsOf(Player p) => Math.Round(p.Points ?? 0, 4);

        /// <summary>Welche der Plätze 1–3 stehen fest, und welche Gruppen müssen ausgespielt werden?</summary>
        public static PodiumStanding FindPodiumTies(IEnumerable<Player> activePlayers)
        {
            var fixedPlaces = new List<PodiumPlace>();
            var tieGroups = new List<PodiumTieGroup>();

            var groups = activePlayers
                .GroupBy(PointsOf)
                .OrderByDescending(g => g.Key)
                .Select(g => g.OrderBy(p => p.Name).ToList());

            int place = 1;
            foreach (var group in groups)
            {
                if (place > PodiumPlaces)
                    break;

                if (group.Count == 1)
                    fixedPlaces.Add(new PodiumPlace(place, group[0], false));
                else
                    tieGroups.Add(new PodiumTieGroup(place, group));

                place += group.Count;
            }

            return new PodiumStanding(fixedPlaces, tieGroups);
        }

        /// <summary>
        /// Spielplan für alle Gruppen. Liefert eine leere Liste, wenn es zu wenige Auffüller für ein Doppel gibt
        /// (dann entscheidet nur die Feinwertung bzw. der Platz wird geteilt).
        /// </summary>
        public static List<PlayoffMatch> PlanPlayoff(IReadOnlyList<PodiumTieGroup> groups, IReadOnlyList<Player> fillers,
            int maxCourts = RoundPlanner.DefaultCourts)
        {
            maxCourts = RoundPlanner.ClampCourts(maxCourts);

            // 1) je Gruppe die Paarungen der einzelnen Stechrunden
            var groupRounds = groups.Select(g => (Group: g, Rounds: PairingsOf(g))).ToList();
            int maxRounds = groupRounds.Count == 0 ? 0 : groupRounds.Max(g => g.Rounds.Count);

            // 2) Gruppen parallel legen; reicht der Platz (Felder/Auffüller) nicht, wird die Runde geteilt
            var rounds = new List<List<Pairing>>();
            for (int r = 0; r < maxRounds; r++)
            {
                var combined = groupRounds
                    .Where(g => r < g.Rounds.Count)
                    .SelectMany(g => g.Rounds[r])
                    .ToList();

                var current = new List<Pairing>();
                foreach (var pairing in combined)
                {
                    int neededFillers = current.Sum(p => p.FillersNeeded) + pairing.FillersNeeded;

                    if (current.Count > 0 && (current.Count >= maxCourts || neededFillers > fillers.Count))
                    {
                        rounds.Add(current);
                        current = new List<Pairing>();
                    }

                    if (pairing.FillersNeeded > fillers.Count)
                        return new List<PlayoffMatch>(); // nicht einmal ein einzelnes Doppel möglich

                    current.Add(pairing);
                }

                if (current.Count > 0)
                    rounds.Add(current);
            }

            // 3) Auffüller zuteilen
            var usage = fillers.ToDictionary(f => f.Id, _ => 0);
            var matches = new List<PlayoffMatch>();

            for (int r = 0; r < rounds.Count; r++)
            {
                var free = fillers.ToList();
                int court = 1;

                foreach (var pairing in rounds[r])
                    matches.Add(CreateMatch(pairing, r + 1, court++, free, usage));
            }

            return matches;
        }

        private sealed record Pairing(int GroupPlace, Player A, Player? B)
        {
            /// <summary>2 Partner, oder 3 Spieler wenn der Gegner ein reines Auffüller-Team ist.</summary>
            public int FillersNeeded => B == null ? 3 : 2;
        }

        private static List<List<Pairing>> PairingsOf(PodiumTieGroup group)
        {
            var p = group.Players;
            Pairing Pair(int a, int b) => new(group.StartPlace, p[a], p[b]);

            switch (p.Count)
            {
                case 2:
                    return new() { new() { Pair(0, 1) } };

                case 3: // jeder gegen jeden, einer pausiert
                    return new() { new() { Pair(0, 1) }, new() { Pair(0, 2) }, new() { Pair(1, 2) } };

                case 4: // jeder gegen jeden auf zwei Feldern
                    return new()
                    {
                        new() { Pair(0, 1), Pair(2, 3) },
                        new() { Pair(0, 2), Pair(1, 3) },
                        new() { Pair(0, 3), Pair(1, 2) }
                    };

                default: // eine Runde: nach Stärke benachbarte Spieler gegeneinander
                    var sorted = p.OrderByDescending(x => x.Strength).ThenBy(x => x.Name).ToList();
                    var round = new List<Pairing>();

                    for (int i = 0; i + 1 < sorted.Count; i += 2)
                        round.Add(new Pairing(group.StartPlace, sorted[i], sorted[i + 1]));

                    if (sorted.Count % 2 == 1)
                        round.Add(new Pairing(group.StartPlace, sorted[^1], null));

                    return new() { round };
            }
        }

        /// <summary>Wählt die Auffüller so, dass die beiden Teams möglichst gleich stark sind.</summary>
        private static PlayoffMatch CreateMatch(Pairing pairing, int round, int court, List<Player> free, Dictionary<int, int> usage)
        {
            Player? bestA = null, bestB1 = null, bestB2 = null;
            int bestCost = int.MaxValue;

            foreach (var partnerA in free)
            {
                int teamA = pairing.A.Strength + partnerA.Strength;

                foreach (var b1 in free)
                {
                    if (b1.Id == partnerA.Id)
                        continue;

                    if (pairing.B != null)
                    {
                        // b1 ist der Partner des zweiten Punktgleichen
                        int cost = Math.Abs(teamA - pairing.B.Strength - b1.Strength)
                                   + FillerReusePenalty * (usage[partnerA.Id] + usage[b1.Id]);

                        if (cost < bestCost)
                            (bestCost, bestA, bestB1, bestB2) = (cost, partnerA, b1, null);
                    }
                    else
                    {
                        // Gegner ist ein reines Auffüller-Team (b1, b2)
                        foreach (var b2 in free)
                        {
                            if (b2.Id == partnerA.Id || b2.Id <= b1.Id)
                                continue;

                            int cost = Math.Abs(teamA - b1.Strength - b2.Strength)
                                       + FillerReusePenalty * (usage[partnerA.Id] + usage[b1.Id] + usage[b2.Id]);

                            if (cost < bestCost)
                                (bestCost, bestA, bestB1, bestB2) = (cost, partnerA, b1, b2);
                        }
                    }
                }
            }

            foreach (var used in new[] { bestA, bestB1, bestB2 })
            {
                if (used == null) continue;
                free.Remove(used);
                usage[used.Id]++;
            }

            return new PlayoffMatch
            {
                Round = round,
                Court = court,
                GroupPlace = pairing.GroupPlace,
                ContenderA = pairing.A,
                PartnerA = bestA!,
                ContenderB = pairing.B ?? bestB1!,
                PartnerB = pairing.B != null ? bestB1! : bestB2!,
                TeamBHasContender = pairing.B != null
            };
        }

        /// <summary>Bilanz der Spieler einer Gruppe aus den bereits eingetragenen Stechspielen.</summary>
        public static List<PlayoffStats> StatsOf(PodiumTieGroup group, IEnumerable<PlayoffMatch> matches)
        {
            var finished = matches.Where(m => m.GroupPlace == group.StartPlace && m.IsFinished).ToList();

            return group.Players.Select(player =>
            {
                int wins = 0, draws = 0, played = 0, pointsFor = 0, pointsAgainst = 0;

                foreach (var m in finished)
                {
                    bool isA = m.ContenderA.Id == player.Id;
                    bool isB = m.TeamBHasContender && m.ContenderB.Id == player.Id;
                    if (!isA && !isB)
                        continue;

                    int own = isA ? m.ScoreA!.Value : m.ScoreB!.Value;
                    int other = isA ? m.ScoreB!.Value : m.ScoreA!.Value;

                    played++;
                    pointsFor += own;
                    pointsAgainst += other;
                    if (own > other) wins++;
                    else if (own == other) draws++;
                }

                return new PlayoffStats(player, wins, draws, played, pointsFor, pointsAgainst);
            }).ToList();
        }

        /// <summary>
        /// Reihenfolge einer Gruppe: Punkte (Sieg 2, Unentschieden 1) → Differenz der Spielpunkte → erzielte Spielpunkte → direkter Vergleich
        /// (nur wenn genau zwei gleich sind) → sonst geteilter Platz.
        /// </summary>
        public static List<PodiumPlace> Rank(PodiumTieGroup group, IEnumerable<PlayoffMatch> matches)
        {
            var all = matches.Where(m => m.GroupPlace == group.StartPlace && m.IsFinished).ToList();

            var buckets = StatsOf(group, all)
                .GroupBy(s => (s.TablePoints, s.PointDifference, s.PointsFor))
                .OrderByDescending(g => g.Key.TablePoints)
                .ThenByDescending(g => g.Key.PointDifference)
                .ThenByDescending(g => g.Key.PointsFor)
                .Select(g => g.Select(s => s.Player).OrderBy(p => p.Name).ToList());

            var result = new List<PodiumPlace>();
            int place = group.StartPlace;

            foreach (var bucket in buckets)
            {
                Player? winner = bucket.Count == 2 ? DirectWinner(bucket[0], bucket[1], all) : null;

                if (winner != null)
                {
                    result.Add(new PodiumPlace(place, winner, false));
                    result.Add(new PodiumPlace(place + 1, bucket.First(p => p.Id != winner.Id), false));
                }
                else
                {
                    foreach (var player in bucket)
                        result.Add(new PodiumPlace(place, player, bucket.Count > 1));
                }

                place += bucket.Count;
            }

            return result;
        }

        private static Player? DirectWinner(Player a, Player b, List<PlayoffMatch> matches)
        {
            int winsA = 0, winsB = 0;

            foreach (var m in matches.Where(m => m.TeamBHasContender))
            {
                bool ab = m.ContenderA.Id == a.Id && m.ContenderB.Id == b.Id;
                bool ba = m.ContenderA.Id == b.Id && m.ContenderB.Id == a.Id;
                if (!ab && !ba)
                    continue;

                if (m.ScoreA == m.ScoreB)
                    continue;   // Unentschieden: keiner gewinnt den direkten Vergleich

                bool teamAWon = m.ScoreA > m.ScoreB;
                if (teamAWon == ab) winsA++; else winsB++;
            }

            return winsA > winsB ? a : winsB > winsA ? b : null;
        }

        /// <summary>
        /// Gesamte Rangfolge der Plätze, die das Podium berühren: feststehende Plätze plus die ausgespielten Gruppen.
        /// Solange eine Gruppe noch offene Spiele hat (oder gar keine gespielt wurden), teilt sie sich ihren Platz.
        /// </summary>
        public static List<PodiumPlace> GetPodium(IEnumerable<Player> activePlayers, IReadOnlyList<PlayoffMatch> matches)
        {
            var standing = FindPodiumTies(activePlayers);
            var result = new List<PodiumPlace>(standing.FixedPlaces);

            foreach (var group in standing.TieGroups)
            {
                var groupMatches = matches.Where(m => m.GroupPlace == group.StartPlace).ToList();
                bool complete = groupMatches.Count > 0 && groupMatches.All(m => m.IsFinished);

                if (complete)
                    result.AddRange(Rank(group, groupMatches));
                else
                    result.AddRange(group.Players.Select(p => new PodiumPlace(group.StartPlace, p, true)));
            }

            return result.OrderBy(p => p.Place).ThenBy(p => p.Player.Name).ToList();
        }
    }
}
