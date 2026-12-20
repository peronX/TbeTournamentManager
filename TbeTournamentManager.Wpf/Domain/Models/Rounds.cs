using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TbeTournamentManager.Wpf.Domain.Models
{
    public class Rounds
    {
        public required int Id { get; set; }
        public required int CourtNr { get; set; }
        public required Matches Match { get; set; }
    }    

}
