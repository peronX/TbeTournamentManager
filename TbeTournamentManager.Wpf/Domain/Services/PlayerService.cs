using Microsoft.Data.Sqlite;
using TbeTournamentManager.Wpf.Domain.Models;

namespace TbeTournamentManager.Wpf.Domain.Services
{
    public class PlayerService
    {
        public List<PlayerPoints> GetAllPlayerWithPoints()
        {
            var list = new List<PlayerPoints>();

            using var conn = DatabaseService.GetConnection();
            conn.Open();

            using var cmd = new SqliteCommand("SELECT Name, SkippedTime, Points, " +
                "PlayedMatches, Id, Gender FROM Players WHERE Disabled != 1 OR " +
                "Disabled IS NULL ORDER BY Points DESC", conn);

            using var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                list.Add(new PlayerPoints
                {
                    Name = reader.GetString(0),
                    SkippedTime = reader.IsDBNull(1) ? 0 : reader.GetInt32(1),
                    // Points ist REAL (halbe Punkte bei Unentschieden)
                    Points = reader.IsDBNull(2) ? 0 : reader.GetDouble(2),
                    PlayedMatches = reader.IsDBNull(3) ? 0 : reader.GetInt32(3),
                    Id = reader.GetInt32(4),
                    Gender = reader.IsDBNull(5) ? null : reader.GetString(5)
                });
            }

            return list;
        }

        public void AddPoints(int playerId)
        {
            using var conn = DatabaseService.GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand("UPDATE Players SET Points = Points + 1 WHERE Id=@id", conn);
            cmd.Parameters.AddWithValue("@id", playerId);
            cmd.ExecuteNonQuery();
        }

        public void SavePlayer(Player player)
        {
            using var conn = DatabaseService.GetConnection();
            conn.Open();

            using var cmd = conn.CreateCommand();

            if (player.Id == 0)
            {
                // Hinweis: Die WinForms-Version verwendete hier die nicht (mehr) vorhandenen Spalten
                // PlayedTogetherWith/IsLeaguePlayer – neue Spieler konnten dadurch nicht gespeichert werden.
                cmd.CommandText = @"
                    -- PlayerClassId wird nicht mehr genutzt, ist in der DB aber NOT NULL → immer 1
                    INSERT INTO Players
                    (Name, PlayerClassId, Strength, StrengthOrigin, SkippedTime, Points, Disabled, PlayedMatches, Gender)
                    VALUES ($name, 1, $strength, $strengthOrigin, $skippedTime, $points, $disabled, $playedMatches, $gender);
                    SELECT last_insert_rowid();
                ";
            }
            else
            {
                cmd.CommandText = @"
                    UPDATE Players SET
                        Name = $name,
                        Strength = $strength,
                        StrengthOrigin = $strengthOrigin,
                        SkippedTime = $skippedTime,
                        Points = $points,
                        Disabled = $disabled,
                        PlayedMatches = $playedMatches,
                        Gender = $gender
                    WHERE Id = $id;
                ";
                cmd.Parameters.AddWithValue("$id", player.Id);
            }

            cmd.Parameters.AddWithValue("$name", player.Name);
            cmd.Parameters.AddWithValue("$strength", player.Strength);
            cmd.Parameters.AddWithValue("$strengthOrigin", (object?)player.StrengthOrigin ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$skippedTime", player.SkippedTime);
            cmd.Parameters.AddWithValue("$points", (object?)player.Points ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$disabled", (object?)player.Disabled ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$playedMatches", (object?)player.PlayedMatches ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$gender", (object?)player.Gender ?? DBNull.Value);

            if (player.Id == 0)
            {
                long id64 = (long)cmd.ExecuteScalar()!;
                player.Id = (int)id64;
            }
            else
            {
                cmd.ExecuteNonQuery();
            }
        }

        public void DeletePlayer(long playerId)
        {
            using var conn = DatabaseService.GetConnection();
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM Players WHERE Id = $id";
            cmd.Parameters.AddWithValue("$id", playerId);
            cmd.ExecuteNonQuery();
        }
    }
}
