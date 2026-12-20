using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using TbeTournamentManager.Wpf.Domain.Models;

namespace TbeTournamentManager.Wpf
{
    internal class Helpers
    {
        public static void ExportTeamsToCsv(List<Team> teams, string filePath)
        {
            var sb = new StringBuilder();

            // Header
            sb.AppendLine("TeamId;PlayerA;StrengthA;PlayerB;StrengthB;TotalStrength");

            foreach (var team in teams)
            {
                int total = team.PlayerA.Strength + team.PlayerB.Strength;

                sb.AppendLine(
                    $"{team.Id};" +
                    $"{team.PlayerA.Name};{team.PlayerA.Strength};" +
                    $"{team.PlayerB.Name};{team.PlayerB.Strength};" +
                    $"{total}"
                );
            }

            File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
        }

    }
}
