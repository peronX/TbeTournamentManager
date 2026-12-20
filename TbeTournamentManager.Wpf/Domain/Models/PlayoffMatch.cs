namespace TbeTournamentManager.Wpf.Domain.Models
{
    /// <summary>
    /// Ein Spiel im Stechen um die Plätze 1–3. Team A ist immer (ContenderA + Auffüller); Team B ist
    /// (ContenderB + Auffüller) oder – bei ungerader Zahl ab 5 Punktgleichen – ein reines Auffüller-Team.
    /// </summary>
    public class PlayoffMatch
    {
        public int Id { get; set; }

        /// <summary>Stechrunde (1, 2, 3 …).</summary>
        public int Round { get; set; }

        /// <summary>Feld innerhalb der Stechrunde (1 bis zur eingestellten Feldzahl).</summary>
        public int Court { get; set; }

        /// <summary>Erster Platz, um den die Gruppe dieses Spiels spielt (1, 2 oder 3).</summary>
        public int GroupPlace { get; set; }

        /// <summary>Punktgleicher Spieler in Team A.</summary>
        public required Player ContenderA { get; set; }
        public required Player PartnerA { get; set; }

        /// <summary>Erster Spieler in Team B: punktgleicher Spieler, wenn <see cref="TeamBHasContender"/>, sonst Auffüller.</summary>
        public required Player ContenderB { get; set; }
        public required Player PartnerB { get; set; }

        public bool TeamBHasContender { get; set; } = true;

        /// <summary>Spielpunkte, null = noch nicht eingetragen.</summary>
        public int? ScoreA { get; set; }
        public int? ScoreB { get; set; }

        public bool IsFinished => ScoreA.HasValue && ScoreB.HasValue;
    }
}
