using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TbeTournamentManager.Wpf.Domain.Models
{
    public class MatchView
    {
        public int Id { get; set; }
        public string TeamA { get; set; } = string.Empty;
        public string TeamB { get; set; } = string.Empty;
        public int TeamAStrength { get; set; }
        public int TeamBStrength { get; set; }
        public int? WinnerTeamId { get; set; }
    }    
}
