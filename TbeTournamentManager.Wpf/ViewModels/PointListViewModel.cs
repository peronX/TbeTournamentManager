using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using TbeTournamentManager.Wpf.Domain.Services;
using TbeTournamentManager.Wpf.Services;

namespace TbeTournamentManager.Wpf.ViewModels
{
    /// <param name="IsSharedRank">true, wenn sich mehrere Spieler diesen Platz teilen</param>
    /// <param name="PointsShare">Schleifchen im Verhältnis zum Führenden (0–1) für den Balken</param>
    public record PointRow(int Rank, string Name, string? Gender, double Points, int PlayedMatches, int SkippedTime,
        bool IsSharedRank, double PointsShare)
    {
        public bool IsPodium => Rank <= 3;
    }

    /// <summary>Punktetabelle (vorher FormPointList).</summary>
    public partial class PointListViewModel : ObservableObject
    {
        public PointListViewModel(PlayerService playerService, TournamentService tournamentService, IDialogService dialog)
        {
            try
            {
                var players = playerService.GetAllPlayerWithPoints();

                // Plätze rund um das Podium inkl. der im Stechen ausgespielten Reihenfolge (Spieler-Id → Platz)
                var podiumPlaces = tournamentService.GetPodium().Places
                    .GroupBy(p => p.Player.Id)
                    .ToDictionary(g => g.Key, g => g.First().Place);

                double maxPoints = players.Count == 0 ? 0 : players.Max(p => p.Points);

                // Platz: gleiche Punkte = gleicher Platz, danach wird übersprungen (1, 1, 3) – passend zum Stechen,
                // bei dem z. B. zwei Punktgleiche auf Platz 1 um die Plätze 1 und 2 spielen.
                var ranked = players
                    .Select((p, index) => (Player: p, Index: index,
                        Rank: podiumPlaces.TryGetValue(p.Id, out int place)
                            ? place
                            : players.Count(other => other.Points > p.Points) + 1))
                    .OrderBy(x => x.Rank)
                    .ThenBy(x => x.Index)
                    .ToList();

                Rows = ranked
                    .Select(x => new PointRow(x.Rank, x.Player.Name, x.Player.Gender, x.Player.Points,
                        x.Player.PlayedMatches, x.Player.SkippedTime,
                        IsSharedRank: ranked.Count(o => o.Rank == x.Rank) > 1,
                        PointsShare: maxPoints > 0 ? Math.Max(0, x.Player.Points) / maxPoints : 0))
                    .ToList();

                Summary = Rows.Count == 0
                    ? "Noch keine Spieler in der Wertung"
                    : $"{Rows.Count} Spieler in der Wertung · Spitze: {maxPoints:0.##} Schleifchen";
            }
            catch (Exception ex)
            {
                dialog.ShowError("Punkte konnten nicht geladen werden: " + ex.Message);
            }

            RowsView = CollectionViewSource.GetDefaultView(Rows);
            RowsView.Filter = o => o is PointRow row && Matches(row);
        }

        public IReadOnlyList<PointRow> Rows { get; } = Array.Empty<PointRow>();

        /// <summary>Gefilterte Ansicht für die Tabelle; Sortieren über die Spaltenköpfe.</summary>
        public ICollectionView RowsView { get; }

        public string Summary { get; } = string.Empty;

        [ObservableProperty] private string searchText = string.Empty;

        /// <summary>Beschriftung des Stech-Knopfs („Plätze ausspielen“); null = Knopf ausblenden.</summary>
        public string? PlayoffText { get; set; }
        public bool ShowPlayoff => PlayoffText != null;
        /// <summary>Stechen ist gerade möglich (keine Runde läuft).</summary>
        public bool CanPlayoff { get; set; }
        /// <summary>Wurde der Stech-Knopf geklickt? Das Hauptfenster startet das Stechen nach dem Schließen.</summary>
        public bool PlayoffRequested { get; set; }

        public int VisibleCount => RowsView.Cast<object>().Count();

        public string EmptyText => Rows.Count == 0
            ? "Noch keine Spieler in der Wertung"
            : $"Kein Spieler gefunden für „{SearchText.Trim()}“";

        partial void OnSearchTextChanged(string value)
        {
            RowsView.Refresh();
            OnPropertyChanged(nameof(VisibleCount));
            OnPropertyChanged(nameof(EmptyText));
        }

        private bool Matches(PointRow row)
        {
            string term = SearchText.Trim();
            return term.Length == 0 || row.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase);
        }
    }
}
