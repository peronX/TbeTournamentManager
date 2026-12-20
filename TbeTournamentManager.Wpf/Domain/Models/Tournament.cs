using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TbeTournamentManager.Wpf.Domain.Models
{
    public class Tournament
    {
        public required int Id { get; set; }
        public required int NumberOfRounds { get; set; }
        public int ActualRound { get; set; }
        public int LenghtOfRound { get; set; }
        /// <summary>Geplante Pause zwischen den Runden in Minuten (null bei alten Turnieren).</summary>
        public int? PauseMinutes { get; set; }
        /// <summary>Eingestellte Zahl der Spielfelder (null bei alten Turnieren, dann 4).</summary>
        public int? Courts { get; set; }
    }
}