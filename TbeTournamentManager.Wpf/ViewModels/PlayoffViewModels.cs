using TbeTournamentManager.Wpf.Domain.Models;
using TbeTournamentManager.Wpf.Domain.Services;

namespace TbeTournamentManager.Wpf.ViewModels
{
    /// <summary>Ein Spielername mit Geschlecht (für die Farbe) und ob er um einen Platz spielt.</summary>
    public record PlayoffName(string Name, string? Gender, bool IsContender);

    /// <summary>Feststehender Platz vor dem Stechen.</summary>
    public record FixedPlaceItem(int Rank, string Name, string? Gender, string Points)
    {
        public bool IsPodium => Rank <= PlayoffPlanner.PodiumPlaces;
    }

    /// <summary>Gruppe der Punktgleichen, die einen Platzbereich ausspielt.</summary>
    public record PlayoffGroupItem(string Title, string Details, IReadOnlyList<PlayoffName> Players);

    /// <summary>Ein Stechspiel im Spielplan.</summary>
    public record PlayoffScheduleMatch(int Court, string GroupText, PlayoffName A1, PlayoffName A2, PlayoffName B1, PlayoffName B2);

    /// <summary>Eine Stechrunde mit ihren Spielen.</summary>
    public record PlayoffScheduleRound(string Title, IReadOnlyList<PlayoffScheduleMatch> Matches);

    /// <summary>Übersicht vor dem Stechen: feststehende Plätze, wer um welche Plätze spielt, Spielplan und Spieldauer.</summary>
    public class PlayoffStartViewModel
    {
        public PlayoffStartViewModel(PlayoffPreview preview, int defaultMinutes)
        {
            FixedPlaces = preview.Standing.FixedPlaces
                .OrderBy(p => p.Place)
                .Select(p => new FixedPlaceItem(p.Place, p.Player.Name, p.Player.Gender, FormatPoints(p.Player)))
                .ToList();

            var contenderIds = preview.Standing.TieGroups.SelectMany(g => g.Players).Select(p => p.Id).ToHashSet();

            Groups = preview.Standing.TieGroups
                .Select(g =>
                {
                    int games = preview.Matches.Count(m => m.GroupPlace == g.StartPlace);
                    string mode = g.Players.Count == 2
                        ? "ein Entscheidungsspiel"
                        : g.Players.Count <= PlayoffPlanner.RoundRobinMaxPlayers ? "jeder gegen jeden" : "eine Runde";

                    return new PlayoffGroupItem(
                        $"Um die Plätze {g.StartPlace}–{g.StartPlace + g.Players.Count - 1}",
                        $"{FormatPoints(g.Players[0])} Schleifchen  ·  {mode}  ·  {games} {(games == 1 ? "Spiel" : "Spiele")}",
                        g.Players.Select(p => new PlayoffName(p.Name, p.Gender, true)).ToList());
                })
                .ToList();

            PlayoffName N(Player p) => new(p.Name, p.Gender, contenderIds.Contains(p.Id));

            Schedule = preview.Matches
                .GroupBy(m => m.Round)
                .OrderBy(g => g.Key)
                .Select(g => new PlayoffScheduleRound(
                    $"Stechrunde {g.Key}",
                    g.OrderBy(m => m.Court)
                        .Select(m => new PlayoffScheduleMatch(m.Court, $"um Platz {m.GroupPlace}",
                            N(m.ContenderA), N(m.PartnerA), N(m.ContenderB), N(m.PartnerB)))
                        .ToList()))
                .ToList();

            Rounds = preview.Rounds;
            Minutes = defaultMinutes.ToString();
        }

        public IReadOnlyList<FixedPlaceItem> FixedPlaces { get; }
        public bool HasFixedPlaces => FixedPlaces.Count > 0;
        public IReadOnlyList<PlayoffGroupItem> Groups { get; }
        public IReadOnlyList<PlayoffScheduleRound> Schedule { get; }
        public int Rounds { get; }
        public string ScheduleTitle => Rounds == 1 ? "SPIELPLAN · 1 STECHRUNDE" : $"SPIELPLAN · {Rounds} STECHRUNDEN";

        /// <summary>Spieldauer je Stechrunde in Minuten (Eingabe).</summary>
        public string Minutes { get; set; }

        private static string FormatPoints(Player player) => (player.Points ?? 0).ToString("0.##");
    }

    /// <param name="Rank">Platz (bei geteilten Plätzen der gemeinsame Platz)</param>
    /// <param name="Status">z. B. „steht fest“, „wird ausgespielt“, „geteilt“, „ausgespielt“</param>
    /// <param name="TablePoints">Punkte im Stechen (Sieg 2, Unentschieden 1)</param>
    /// <param name="Record">Bilanz Siege / Unentschieden / Niederlagen</param>
    public record PodiumRow(int Rank, bool Shared, string Name, string? Gender, string Points, string Status,
        string TablePoints, string Record, string Score)
    {
        public bool IsPodium => Rank <= PlayoffPlanner.PodiumPlaces;
        public bool IsPending => Status == PodiumViewModel.PendingStatus;
    }

    /// <summary>Eine Stufe des Siegertreppchens (Platz 1, 2 oder 3) mit allen Spielern auf diesem Platz.</summary>
    public record PodiumStep(int Rank, string Title, IReadOnlyList<PlayoffName> Players, string Points, bool IsPending)
    {
        /// <summary>Höhe des Sockels: Platz 1 am höchsten.</summary>
        public double PedestalHeight => Rank switch { 1 => 96, 2 => 70, _ => 50 };
    }

    /// <summary>Plätze rund um das Podium, bei einem Stechen mit Punkten und Spielpunkten.</summary>
    public class PodiumViewModel
    {
        public const string PendingStatus = "wird ausgespielt";

        public PodiumViewModel(PodiumResult result)
        {
            var stats = result.Stats.ToDictionary(s => s.Player.Id);

            Rows = result.Places.Select(p =>
            {
                stats.TryGetValue(p.Player.Id, out var s);

                string status = p.Shared && result.PlayoffPending ? PendingStatus
                    : p.Shared ? "geteilt"
                    : s != null ? "ausgespielt"
                    : "steht fest";

                return new PodiumRow(
                    p.Place,
                    p.Shared,
                    p.Player.Name,
                    p.Player.Gender,
                    (p.Player.Points ?? 0).ToString("0.##"),
                    status,
                    s != null ? s.TablePoints.ToString() : "–",
                    s != null ? $"{s.Wins} / {s.Draws} / {s.Losses}" : "–",
                    s != null ? $"{s.PointsFor}:{s.PointsAgainst}" : "–");
            }).ToList();

            // Siegertreppchen: Reihenfolge 2 – 1 – 3 wie auf einem echten Podest
            Steps = new[] { 2, 1, 3 }
                .Select(rank =>
                {
                    var onPlace = result.Places.Where(p => p.Place == rank).ToList();
                    bool pending = onPlace.Any(p => p.Shared) && result.PlayoffPending;
                    return new PodiumStep(
                        rank,
                        $"{rank}. Platz",
                        onPlace.Select(p => new PlayoffName(p.Player.Name, p.Player.Gender, false)).ToList(),
                        onPlace.Count == 0 ? string.Empty : $"{(onPlace[0].Player.Points ?? 0):0.##} Schleifchen",
                        pending);
                })
                .ToList();

            bool shared = result.Places.Any(p => p.Shared && p.Place <= PlayoffPlanner.PodiumPlaces);
            IsPending = result.PlayoffPending;

            Headline = result.PlayoffPending
                ? "Zwischenstand – das Stechen läuft noch"
                : shared ? "Plätze (teilweise geteilt)" : "Die Plätze stehen fest";

            StatusText = result.PlayoffPending ? "Stechen läuft" : "Endergebnis";

            Hint = result.PlayoffPending
                ? "Geteilte Plätze werden noch ausgespielt."
                : shared
                    ? "Geteilte Plätze: gleiche Schleifchen und – falls gespielt – auch im Stechen gleich."
                    : "Reihenfolge im Stechen: Punkte (Sieg 2, Unentschieden 1), dann Differenz der Spielpunkte, dann erzielte Spielpunkte, dann direkter Vergleich.";
        }

        public IReadOnlyList<PodiumRow> Rows { get; }
        public IReadOnlyList<PodiumStep> Steps { get; }
        public bool IsPending { get; }
        public string Headline { get; }
        public string StatusText { get; }
        public string Hint { get; }
    }
}
