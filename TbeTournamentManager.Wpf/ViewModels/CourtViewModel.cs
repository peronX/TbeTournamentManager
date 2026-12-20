using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TbeTournamentManager.Wpf.Application.Enums;
using TbeTournamentManager.Wpf.Domain.Models;
using TbeTournamentManager.Wpf.Domain.Services;

namespace TbeTournamentManager.Wpf.ViewModels
{
    /// <summary>
    /// Ein Spielfeld mit zwei Teams (ersetzt die je Feld kopierten Labels/Buttons/Flags der WinForms-Version).
    /// Im Stechen um die Plätze zeigt das Feld statt der Sieger-Knöpfe zwei Eingabefelder für die Spielpunkte.
    /// </summary>
    public partial class CourtViewModel : ObservableObject
    {
        private const string EmptyName = "-";
        private readonly Action<CourtViewModel, MatchResult>? _onResultRequested;
        private readonly Action<CourtViewModel, string, string>? _onScoreRequested;

        /// <param name="onRetireRequested">Knopf „ausgeschieden“ am Namen; null = kein Knopf.</param>
        /// <param name="retiredIds">Bereits ausgeschiedene Spieler (werden durchgestrichen, ohne Knopf).</param>
        /// <param name="skipCounts">Aussetzer je Spieler-Id, hinter dem Namen in Klammern; null = nicht anzeigen.</param>
        public CourtViewModel(int courtNumber, Matches? match, Action<CourtViewModel, MatchResult>? onResultRequested,
            Action<Player>? onRetireRequested = null, IReadOnlySet<int>? retiredIds = null,
            IReadOnlyDictionary<int, int>? skipCounts = null)
        {
            CourtNumber = courtNumber;
            Match = match;
            _onResultRequested = onResultRequested;
            result = match != null ? TournamentService.ResultOf(match) : MatchResult.None;

            PlayerSlotViewModel Slot(Player? player)
            {
                if (player == null)
                    return new PlayerSlotViewModel(EmptyName);

                bool retired = retiredIds?.Contains(player.Id) == true;
                int? skips = skipCounts == null ? null : skipCounts.GetValueOrDefault(player.Id);
                return new PlayerSlotViewModel(player, retired, retired ? null : onRetireRequested, skips);
            }

            SlotA1 = Slot(match?.TeamA.PlayerA);
            SlotA2 = Slot(match?.TeamA.PlayerB);
            SlotB1 = Slot(match?.TeamB.PlayerA);
            SlotB2 = Slot(match?.TeamB.PlayerB);
        }

        /// <summary>Feld im Stechen: Spieler 1 je Team ist der Punktgleiche, Spieler 2 sein Auffüller.</summary>
        public CourtViewModel(int courtNumber, PlayoffMatch playoffMatch, Action<CourtViewModel, string, string> onScoreRequested)
        {
            CourtNumber = courtNumber;
            PlayoffMatch = playoffMatch;
            _onScoreRequested = onScoreRequested;
            scoreAText = playoffMatch.ScoreA?.ToString() ?? string.Empty;
            scoreBText = playoffMatch.ScoreB?.ToString() ?? string.Empty;
            result = ResultOf(playoffMatch);

            // im Stechen kann niemand per Knopf ausscheiden: der Spielplan würde nicht mehr passen
            SlotA1 = new PlayerSlotViewModel(playoffMatch.ContenderA, false, null);
            SlotA2 = new PlayerSlotViewModel(playoffMatch.PartnerA, false, null);
            SlotB1 = new PlayerSlotViewModel(playoffMatch.ContenderB, false, null);
            SlotB2 = new PlayerSlotViewModel(playoffMatch.PartnerB, false, null);
        }

        /// <summary>Die vier Namensschilder des Feldes (Team A oben, Team B unten).</summary>
        public PlayerSlotViewModel SlotA1 { get; }
        public PlayerSlotViewModel SlotA2 { get; }
        public PlayerSlotViewModel SlotB1 { get; }
        public PlayerSlotViewModel SlotB2 { get; }

        public int CourtNumber { get; }
        public string Title => $"Feld {CourtNumber}";
        public Matches? Match { get; }
        public PlayoffMatch? PlayoffMatch { get; }

        public bool IsPlayoff => PlayoffMatch != null;
        public bool IsNormalMatch => !IsPlayoff;
        public bool HasMatch => Match != null || IsPlayoff;
        private bool HasNormalMatch => Match != null;

        public string PlayoffCaption => PlayoffMatch != null ? $"Stechen um Platz {PlayoffMatch.GroupPlace}" : string.Empty;

        /// <summary>Der erste Spieler des Teams spielt selbst um den Platz (wird im Feld markiert).</summary>
        public bool IsTeamAContender => IsPlayoff;
        public bool IsTeamBContender => PlayoffMatch?.TeamBHasContender == true;

        public string TeamAPlayer1 => PlayoffMatch?.ContenderA.Name ?? Match?.TeamA.PlayerA.Name ?? EmptyName;
        public string TeamAPlayer2 => PlayoffMatch?.PartnerA.Name ?? Match?.TeamA.PlayerB.Name ?? EmptyName;
        public string TeamBPlayer1 => PlayoffMatch?.ContenderB.Name ?? Match?.TeamB.PlayerA.Name ?? EmptyName;
        public string TeamBPlayer2 => PlayoffMatch?.PartnerB.Name ?? Match?.TeamB.PlayerB.Name ?? EmptyName;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsTeamAHighlighted), nameof(IsTeamBHighlighted), nameof(IsDraw))]
        private MatchResult result;

        /// <summary>Spielpunkte im Stechen (als Text, damit auch leere/ungültige Eingaben gemeldet werden können).</summary>
        [ObservableProperty]
        private string scoreAText = string.Empty;

        [ObservableProperty]
        private string scoreBText = string.Empty;

        /// <summary>Team A gewonnen oder Unentschieden → Namensfelder/Button hervorheben.</summary>
        public bool IsTeamAHighlighted => Result is MatchResult.TeamA or MatchResult.Draw;
        public bool IsTeamBHighlighted => Result is MatchResult.TeamB or MatchResult.Draw;
        public bool IsDraw => Result == MatchResult.Draw;

        [RelayCommand(CanExecute = nameof(HasNormalMatch))]
        private void TeamAWin() => _onResultRequested?.Invoke(this, MatchResult.TeamA);

        [RelayCommand(CanExecute = nameof(HasNormalMatch))]
        private void TeamBWin() => _onResultRequested?.Invoke(this, MatchResult.TeamB);

        [RelayCommand(CanExecute = nameof(HasNormalMatch))]
        private void SetDraw() => _onResultRequested?.Invoke(this, MatchResult.Draw);

        [RelayCommand(CanExecute = nameof(IsPlayoff))]
        private void SaveScore() => _onScoreRequested?.Invoke(this, ScoreAText, ScoreBText);

        /// <summary>Nach dem Speichern der Spielpunkte: Sieger-Markierung aktualisieren.</summary>
        public void RefreshPlayoffResult()
        {
            if (PlayoffMatch != null)
                Result = ResultOf(PlayoffMatch);
        }

        private static MatchResult ResultOf(PlayoffMatch match)
        {
            if (!match.IsFinished)
                return MatchResult.None;

            return match.ScoreA > match.ScoreB ? MatchResult.TeamA
                : match.ScoreA < match.ScoreB ? MatchResult.TeamB
                : MatchResult.Draw;
        }
    }
}
