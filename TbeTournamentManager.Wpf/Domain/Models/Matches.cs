namespace TbeTournamentManager.Wpf.Domain.Models
{
    public class Matches
    {
        /// <summary>Wert von <see cref="WinnerTeamId"/> bei Unentschieden (bisher Magic Number 99).</summary>
        public const int DrawWinnerTeamId = 99;

        public required int Id { get; set; }
        public required Team TeamA { get; set; }
        public required Team TeamB { get; set; }
        public int? WinnerTeamId { get; set; }
    }
}
