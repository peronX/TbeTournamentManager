using Microsoft.Data.Sqlite;
using TbeTournamentManager.Wpf.Domain.Models;

namespace TbeTournamentManager.Wpf.Domain.Services
{
    public class TeamService
    {
        public static Team ParseTeam(string teamText, int teamId, SqliteConnection conn)
        {
            var parts = teamText.Split(" / ");

            if (parts.Length != 2)
                throw new Exception($"Invalid team format: {teamText}");

            var playerA = DatabaseService.GetPlayerByName(parts[0].Trim(), conn);
            var playerB = DatabaseService.GetPlayerByName(parts[1].Trim(), conn);

            return new Team
            {
                Id = teamId,
                PlayerA = playerA,
                PlayerB = playerB
            };
        }

    }
}
