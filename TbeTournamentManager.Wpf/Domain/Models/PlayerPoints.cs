namespace TbeTournamentManager.Wpf.Domain.Models
{
    public class PlayerPoints
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int SkippedTime { get; set; }
        // double statt int: bei Unentschieden gibt es halbe Punkte
        public double Points { get; set; }
        public int PlayedMatches { get; set; }
        public string? Gender { get; set; }
    }
}
