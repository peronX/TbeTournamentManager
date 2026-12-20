namespace TbeTournamentManager.Wpf.Domain.Models
{
    public class Player
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;

        public int Strength { get; set; }
        public int? StrengthOrigin { get; set; }

        public double? Points { get; set; }

        public int? PlayedMatches { get; set; }

        public int SkippedTime { get; set; } = 0;

        public string? Gender { get; set; }

        public int? Disabled { get; set; }
    }
}