using Microsoft.Data.Sqlite;
using System.Text.Json;
using TbeTournamentManager.Wpf.Domain.Models;
using TbeTournamentManager.Wpf.Domain.Services;

namespace TbeTournamentManager.Wpf.Infrastructure
{
    public static class PlayerRepository
    {
        // Spalten, nach denen sortiert werden darf (ORDER BY wird per String gebaut → Whitelist)
        private static readonly HashSet<string> AllowedOrderColumns = new(StringComparer.OrdinalIgnoreCase)
        {
            "Id", "Name", "Strength", "StrengthOrigin", "Points", "PlayedMatches", "SkippedTime", "Gender", "Disabled"
        };

        public static List<Player> GetAll(bool includeDisabled = false, string orderByColumn = "Id")
        {
            if (!AllowedOrderColumns.Contains(orderByColumn))
                orderByColumn = "Id";

            var list = new List<Player>();
            using var conn = DatabaseService.GetConnection();
            conn.Open();

            string condition = includeDisabled ? "" : "WHERE Disabled != 1 OR Disabled IS NULL";

            var cmd = new SqliteCommand(
                $"SELECT Id, Name, Strength, StrengthOrigin, Points, PlayedMatches, SkippedTime, Gender, Disabled FROM Players {condition} ORDER BY {orderByColumn}",
                conn);

            var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                list.Add(new Player
                {
                    Id = reader.GetInt32(0),
                    Name = reader.GetString(1),

                    Strength = reader.GetInt32(2),
                    StrengthOrigin = reader.IsDBNull(3) ? null : reader.GetInt32(3),

                    Points = reader.IsDBNull(4) ? null : reader.GetDouble(4),

                    PlayedMatches = reader.IsDBNull(5) ? null : reader.GetInt32(5),

                    SkippedTime = reader.IsDBNull(6) ? 0 : reader.GetInt32(6),

                    Gender = reader.IsDBNull(7) ? null : reader.GetString(7),

                    Disabled = reader.IsDBNull(8) ? null : reader.GetInt32(8)
                });
            }

            return list;
        }

    }
}
