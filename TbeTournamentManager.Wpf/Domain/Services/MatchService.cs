using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TbeTournamentManager.Wpf.Domain.Models;

namespace TbeTournamentManager.Wpf.Domain.Services
{
    public class MatchService
    {
        private PlayerService playerService = new PlayerService();




        public List<MatchView> ConvertMatches(List<Matches> matches)
        {
            return matches.Select(m => new MatchView
            {
                Id = m.Id,
                TeamA = $"{m.TeamA.PlayerA.Name} & {m.TeamA.PlayerB.Name}",
                TeamB = $"{m.TeamB.PlayerA.Name} & {m.TeamB.PlayerB.Name}",
                TeamAStrength = m.TeamA.PlayerA.Strength + m.TeamA.PlayerB.Strength,
                TeamBStrength = m.TeamB.PlayerA.Strength + m.TeamB.PlayerB.Strength,
                WinnerTeamId = m.WinnerTeamId
            })
            .ToList();
        }

        public void SaveMatchAndWinner(){

        }
    }
}
