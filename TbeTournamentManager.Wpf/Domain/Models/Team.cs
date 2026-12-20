using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TbeTournamentManager.Wpf.Domain.Models
{
    public class Team
    {
        public required int Id { get; set; }
        public required Player PlayerA { get; set; }
        public required Player PlayerB { get; set; }
    }    

}
