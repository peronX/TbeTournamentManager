using Microsoft.Data.Sqlite;
using System.Net.NetworkInformation;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using TbeTournamentManager.Wpf.Domain.Models;


namespace TbeTournamentManager.Wpf.Domain.Services
{

    public static class DatabaseService
    {
        // Pfad wird einmal zentral berechnet (vorher erst in GetConnection gesetzt)
        public static string DbPath { get; } = ResolveDbPath();

        private static string ResolveDbPath()
        {
#if DEBUG
            // Debug: DB im Projektordner verwenden (bin\<Platform>\Debug\net8.0-windows → Projektordner)
            string? dir = AppContext.BaseDirectory;
            while (dir != null)
            {
                string candidate = Path.Combine(dir, "Data", "tournament.db");
                if (File.Exists(candidate) && File.Exists(Path.Combine(dir, "TbeTournamentManager.Wpf.csproj")))
                    return candidate;
                dir = Path.GetDirectoryName(dir);
            }
#endif
            return Path.Combine(AppContext.BaseDirectory, "Data", "tournament.db");
        }

        public static SqliteConnection GetConnection()
        {
            return new SqliteConnection($"Data Source={DbPath};Mode=ReadWrite");
        }

        public static bool CanOpenDatabase()
        {
            try
            {
                if (!File.Exists(DbPath))
                    return false;

                using var conn = GetConnection();

                conn.Open();
                return true;
            }
            catch
            {
                return false;
            }
        }


        public static void ClearPlayedTogether()
        {
            using var conn = GetConnection();
            conn.Open();

            var deletePlayedAgainst = new SqliteCommand("DELETE FROM PlayedTogether;", conn);
            deletePlayedAgainst.ExecuteNonQuery();
        }

        public static int GetActualRoundId()
        {
            using var conn = GetConnection();
            conn.Open();

            var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT ActualRound FROM Tournament;";

            var result = cmd.ExecuteScalar();

            return Convert.ToInt32(result);
        }

        public static int GetOpenMatchesCount(int roundId)
        {
            using var conn = GetConnection();
            conn.Open();

            string sql = @"
                SELECT COUNT(*)
                FROM RoundMatches
                WHERE RoundId = @roundId
                  AND (WinnerTeam IS NULL OR WinnerTeam = '');
            ";

            using var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@roundId", roundId);

            object? result = cmd.ExecuteScalar();

            return Convert.ToInt32(result);
        }


        // ---------------------------------------------------------------- Atomar speichern
        // Rundenstart und Ergebnis bestehen aus vielen Schreibvorgängen. Sie laufen in EINER Transaktion,
        // damit bei einem Fehler (z. B. Datenbank in einem anderen Programm geöffnet) nichts halb gespeichert wird.

        /// <summary>Führt <paramref name="action"/> in einer Transaktion aus: alles oder nichts.</summary>
        public static void RunInTransaction(Action<SqliteConnection, SqliteTransaction> action) =>
            RunInTransaction<object?>((conn, tx) =>
            {
                action(conn, tx);
                return null;
            });

        /// <summary>Führt <paramref name="func"/> in einer Transaktion aus: alles oder nichts.</summary>
        public static T RunInTransaction<T>(Func<SqliteConnection, SqliteTransaction, T> func)
        {
            using var conn = GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();

            try
            {
                T result = func(conn, tx);
                tx.Commit();
                return result;
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }

        private static SqliteCommand Command(string sql, SqliteConnection conn, SqliteTransaction tx) => new(sql, conn, tx);

        // ---------------------------------------------------------------- Sicherung

        /// <summary>So viele Sicherungen bleiben im Ordner „Backups“ erhalten; ältere werden gelöscht.</summary>
        public const int MaxBackups = 30;

        public static string BackupFolder => Path.Combine(Path.GetDirectoryName(DbPath)!, "Backups");

        /// <summary>
        /// Kopiert die Datenbank nach Data\Backups\tournament_JJJJ-MM-TT_HH-MM-SS.db (über die SQLite-Sicherung,
        /// also auch bei geöffneter Datenbank vollständig) und liefert den Pfad der Kopie.
        /// </summary>
        public static string BackupDatabase()
        {
            Directory.CreateDirectory(BackupFolder);
            string file = Path.Combine(BackupFolder, $"tournament_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.db");

            using (var source = GetConnection())
            using (var target = new SqliteConnection($"Data Source={file};Pooling=False"))
            {
                source.Open();
                target.Open();
                source.BackupDatabase(target);
            }

            foreach (var old in Directory.GetFiles(BackupFolder, "tournament_*.db")
                         .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
                         .Skip(MaxBackups))
            {
                try { File.Delete(old); } catch { /* gesperrt o. Ä.: beim nächsten Mal */ }
            }

            return file;
        }

        // ---------------------------------------------------------------- Rundenstart zurücknehmen

        /// <summary>Stand der Zähler eines Spielers vor einem Rundenstart (Werte unverändert aus der DB, auch NULL).</summary>
        public record PlayerCounters(int Id, object Points, object SkippedTime, object PlayedMatches);

        public record SkipLogEntry(int Round, int PlayerId, int Compensated);

        public static List<PlayerCounters> LoadPlayerCounters(SqliteConnection conn, SqliteTransaction tx)
        {
            var list = new List<PlayerCounters>();
            using var cmd = Command("SELECT Id, Points, SkippedTime, PlayedMatches FROM Players;", conn, tx);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                list.Add(new PlayerCounters(reader.GetInt32(0), reader.GetValue(1), reader.GetValue(2), reader.GetValue(3)));
            return list;
        }

        public static List<SkipLogEntry> LoadSkipLog(SqliteConnection conn, SqliteTransaction tx)
        {
            var list = new List<SkipLogEntry>();
            using var cmd = Command("SELECT Round, PlayerId, Compensated FROM SkipLog;", conn, tx);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                list.Add(new SkipLogEntry(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2)));
            return list;
        }

        /// <summary>
        /// Macht einen Rundenstart rückgängig: Runde, Paarungen und Begegnungen löschen, Punkte/Zähler der Spieler und
        /// das Aussetzer-Protokoll auf den Stand vor dem Start setzen. Nur sinnvoll, solange kein Ergebnis eingetragen ist.
        /// </summary>
        public static void UndoRoundStart(int round, List<PlayerCounters> players, List<SkipLogEntry> skipLog,
            SqliteConnection conn, SqliteTransaction tx)
        {
            void Exec(string sql)
            {
                using var cmd = Command(sql, conn, tx);
                cmd.Parameters.AddWithValue("@round", round);
                cmd.ExecuteNonQuery();
            }

            Exec("DELETE FROM RoundMatches WHERE RoundId IN (SELECT Id FROM Rounds WHERE RoundNumber = @round);");
            Exec("DELETE FROM Rounds WHERE RoundNumber = @round;");
            // Runden-Id = Rundennummer: Zähler zurücksetzen, damit der nächste Start wieder dieselbe Id bekommt
            Exec("UPDATE sqlite_sequence SET seq = (SELECT COALESCE(MAX(Id), 0) FROM Rounds) WHERE name = 'Rounds';");
            Exec("DELETE FROM PlayedTogether WHERE Round = @round;");
            Exec("DELETE FROM PlayedAgainst WHERE Round = @round;");
            Exec("DELETE FROM SkipLog;");

            foreach (var p in players)
            {
                using var cmd = Command("UPDATE Players SET Points = @points, SkippedTime = @skipped, PlayedMatches = @played WHERE Id = @id;", conn, tx);
                cmd.Parameters.AddWithValue("@points", p.Points);
                cmd.Parameters.AddWithValue("@skipped", p.SkippedTime);
                cmd.Parameters.AddWithValue("@played", p.PlayedMatches);
                cmd.Parameters.AddWithValue("@id", p.Id);
                cmd.ExecuteNonQuery();
            }

            foreach (var s in skipLog)
            {
                using var cmd = Command("INSERT INTO SkipLog (Round, PlayerId, Compensated) VALUES (@r, @p, @c);", conn, tx);
                cmd.Parameters.AddWithValue("@r", s.Round);
                cmd.Parameters.AddWithValue("@p", s.PlayerId);
                cmd.Parameters.AddWithValue("@c", s.Compensated);
                cmd.ExecuteNonQuery();
            }

            UpdateActualRoundId(round - 1, conn, tx);
        }

        public static void UpdateActualRoundId(int newValue, SqliteConnection conn, SqliteTransaction tx)
        {
            using var cmd = Command("UPDATE Tournament SET ActualRound = $newValue WHERE Id = 1;", conn, tx);
            cmd.Parameters.AddWithValue("$newValue", newValue);
            cmd.ExecuteNonQuery();
        }

        public static void SetSkippedCountOfPlayer(int playerId, SqliteConnection conn, SqliteTransaction tx)
        {
            using var cmd = Command("UPDATE Players SET SkippedTime = 1 WHERE Id = @playerId;", conn, tx);
            cmd.Parameters.AddWithValue("@playerId", playerId);
            cmd.ExecuteNonQuery();
        }

        public static int SaveRoundWithMatches(List<Matches> matches, int roundNumber, bool isStrengthRound,
            SqliteConnection conn, SqliteTransaction tx)
        {
            using (var cmdRound = Command("INSERT INTO Rounds (RoundNumber, IsStrengthRound) VALUES (@roundNumber, @isStrengthRound);", conn, tx))
            {
                cmdRound.Parameters.AddWithValue("@roundNumber", roundNumber);
                cmdRound.Parameters.AddWithValue("@isStrengthRound", isStrengthRound ? 1 : 0);
                cmdRound.ExecuteNonQuery();
            }

            long roundId;
            using (var cmdLast = Command("SELECT last_insert_rowid();", conn, tx))
                roundId = (long)cmdLast.ExecuteScalar()!;

            foreach (var (match, index) in matches.Select((m, i) => (m, i)))
            {
                using var cmdMatch = Command(@"
                    INSERT INTO RoundMatches (RoundId, CourtId, TeamA, TeamB, WinnerTeam)
                    VALUES (@roundId, @courtId, @teamA, @teamB, NULL);", conn, tx);
                cmdMatch.Parameters.AddWithValue("@roundId", roundId);
                cmdMatch.Parameters.AddWithValue("@courtId", index + 1);
                cmdMatch.Parameters.AddWithValue("@teamA", $"{match.TeamA.PlayerA.Name} / {match.TeamA.PlayerB.Name}");
                cmdMatch.Parameters.AddWithValue("@teamB", $"{match.TeamB.PlayerA.Name} / {match.TeamB.PlayerB.Name}");
                cmdMatch.ExecuteNonQuery();
            }

            return (int)roundId;
        }

        public static void SavePlayedTogetherFromMatches(List<Matches> matches, int round, SqliteConnection conn, SqliteTransaction tx)
        {
            foreach (var team in matches.SelectMany(m => new[] { m.TeamA, m.TeamB }))
                InsertPair("PlayedTogether", team.PlayerA.Id, team.PlayerB.Id, round, conn, tx);
        }

        public static void SavePlayedAgainstFromMatches(List<Matches> matches, int round, SqliteConnection conn, SqliteTransaction tx)
        {
            foreach (var match in matches)
                foreach (var pA in new[] { match.TeamA.PlayerA, match.TeamA.PlayerB })
                    foreach (var pB in new[] { match.TeamB.PlayerA, match.TeamB.PlayerB })
                        InsertPair("PlayedAgainst", pA.Id, pB.Id, round, conn, tx);
        }

        private static void InsertPair(string table, int a, int b, int round, SqliteConnection conn, SqliteTransaction tx)
        {
            if (a > b)
                (a, b) = (b, a);

            using var cmd = Command($"INSERT OR IGNORE INTO {table} (PlayerAId, PlayerBId, Round) VALUES (@a, @b, @round);", conn, tx);
            cmd.Parameters.AddWithValue("@a", a);
            cmd.Parameters.AddWithValue("@b", b);
            cmd.Parameters.AddWithValue("@round", round);
            cmd.ExecuteNonQuery();
        }

        /// <summary>
        /// Zählt bei allen Spielern auf den Feldern ein Spiel hoch. Nur diese – nicht Aussetzer, Ausgeschiedene
        /// oder Deaktivierte: Der Zähler entscheidet mit, wer aussetzt, und wäre für Rückkehrer und Nachzügler sonst zu hoch.
        /// </summary>
        public static void UpdatePlayCountOfPlayers(List<Matches> matches, SqliteConnection conn, SqliteTransaction tx)
        {
            var ids = matches
                .SelectMany(m => new[] { m.TeamA.PlayerA.Id, m.TeamA.PlayerB.Id, m.TeamB.PlayerA.Id, m.TeamB.PlayerB.Id })
                .Distinct()
                .ToList();

            if (ids.Count == 0)
                return;

            using var cmd = Command(
                $"UPDATE Players SET PlayedMatches = COALESCE(PlayedMatches, 0) + 1 WHERE Id IN ({string.Join(", ", ids)});", conn, tx);
            cmd.ExecuteNonQuery();
        }

        /// <summary>Merkt sich die Aussetzer einer Runde und ob sie dafür Punkte bekommen haben.</summary>
        public static void LogSkips(int round, List<Player> skippedPlayers, bool compensated, SqliteConnection conn, SqliteTransaction tx)
        {
            foreach (var player in skippedPlayers)
            {
                using var cmd = Command(
                    "INSERT OR REPLACE INTO SkipLog (Round, PlayerId, Compensated) VALUES (@round, @playerId, @compensated);", conn, tx);
                cmd.Parameters.AddWithValue("@round", round);
                cmd.Parameters.AddWithValue("@playerId", player.Id);
                cmd.Parameters.AddWithValue("@compensated", compensated ? 1 : 0);
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Gab es in diesem Turnier schon Punkte fürs Aussetzen?</summary>
        public static bool HasCompensatedSkips(SqliteConnection conn, SqliteTransaction tx)
        {
            using var cmd = Command("SELECT COUNT(*) FROM SkipLog WHERE Compensated = 1;", conn, tx);
            return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }

        /// <summary>
        /// Gleicht alle bisher unbezahlten Aussetzer nachträglich aus (Punkte eines Unentschiedens je Aussetzen,
        /// wie <see cref="AddSkipCompensation"/>). Liefert die Anzahl der nachgezogenen Aussetzer.
        /// </summary>
        public static int CompensateOpenSkips(SqliteConnection conn, SqliteTransaction tx)
        {
            using var count = Command("SELECT COUNT(*) FROM SkipLog WHERE Compensated = 0;", conn, tx);
            int open = Convert.ToInt32(count.ExecuteScalar());

            if (open > 0)
            {
                using var pay = Command(@"
                    UPDATE Players
                    SET Points = COALESCE(Points, 0)
                               + (SELECT COUNT(*) FROM SkipLog s WHERE s.PlayerId = Players.Id AND s.Compensated = 0)
                                 * @drawPoints
                    WHERE Id IN (SELECT PlayerId FROM SkipLog WHERE Compensated = 0);", conn, tx);
                pay.Parameters.AddWithValue("@drawPoints", DrawPoints);
                pay.ExecuteNonQuery();

                using var mark = Command("UPDATE SkipLog SET Compensated = 1 WHERE Compensated = 0;", conn, tx);
                mark.ExecuteNonQuery();
            }

            return open;
        }

        /// <summary>
        /// Punkteausgleich fürs Aussetzen: jeder Spieler bekommt die Punkte eines Unentschiedens
        /// (<see cref="DrawPoints"/>, wie in <see cref="SetPointsForPlayer"/>).
        /// </summary>
        public static void AddSkipCompensation(List<Player> skippedPlayers, SqliteConnection conn, SqliteTransaction tx)
        {
            foreach (var player in skippedPlayers)
            {
                using var cmd = Command(@"
                    UPDATE Players
                    SET Points = COALESCE(Points, 0) + @drawPoints
                    WHERE Id = @playerId;", conn, tx);
                cmd.Parameters.AddWithValue("@drawPoints", DrawPoints);
                cmd.Parameters.AddWithValue("@playerId", player.Id);
                cmd.ExecuteNonQuery();
            }
        }

        public static string? GetWinnerTeam(int roundId, int courtId, SqliteConnection conn, SqliteTransaction tx)
        {
            using var cmd = Command("SELECT WinnerTeam FROM RoundMatches WHERE RoundId = @roundId AND CourtId = @courtId;", conn, tx);
            cmd.Parameters.AddWithValue("@roundId", roundId);
            cmd.Parameters.AddWithValue("@courtId", courtId);

            object? result = cmd.ExecuteScalar();
            return result == null || result == DBNull.Value ? null : Convert.ToString(result);
        }

        public static void SetWinnerTeam(int roundId, int courtId, string winner, SqliteConnection conn, SqliteTransaction tx)
        {
            using var cmd = Command("UPDATE RoundMatches SET WinnerTeam = @winner WHERE RoundId = @roundId AND CourtId = @courtId;", conn, tx);
            cmd.Parameters.AddWithValue("@winner", winner);
            cmd.Parameters.AddWithValue("@roundId", roundId);
            cmd.Parameters.AddWithValue("@courtId", courtId);
            cmd.ExecuteNonQuery();
        }

        /// <summary>Schleifchen für jeden Sieger – für alle gleich, unabhängig von der Spielklasse.</summary>
        public const double WinPoints = 2;

        /// <summary>Schleifchen bei Unentschieden (für alle vier) und als Ausgleich fürs Aussetzen.</summary>
        public const double DrawPoints = 1;

        /// <summary>Sieg: <see cref="WinPoints"/> für jeden Sieger; Unentschieden: <see cref="DrawPoints"/> für alle vier.</summary>
        public static void SetPointsForPlayer(Matches match, int winnerTeamId, bool bothEqual, SqliteConnection conn, SqliteTransaction tx)
        {
            var players = bothEqual
                ? new[] { match.TeamA.PlayerA, match.TeamA.PlayerB, match.TeamB.PlayerA, match.TeamB.PlayerB }
                : winnerTeamId == match.TeamA.Id
                    ? new[] { match.TeamA.PlayerA, match.TeamA.PlayerB }
                    : new[] { match.TeamB.PlayerA, match.TeamB.PlayerB };

            foreach (var player in players)
            {
                using var cmd = Command("UPDATE Players SET Points = COALESCE(Points, 0) + @addPoints WHERE Id = @playerId;", conn, tx);
                cmd.Parameters.AddWithValue("@addPoints", bothEqual ? DrawPoints : WinPoints);
                cmd.Parameters.AddWithValue("@playerId", player.Id);
                cmd.ExecuteNonQuery();
            }
        }

        public static void RemovePointsForPlayer(Player player, bool bothEqual, SqliteConnection conn, SqliteTransaction tx)
        {
            // abziehen, aber nie unter 0
            using var cmd = Command("UPDATE Players SET Points = MAX(COALESCE(Points, 0) - @dec, 0) WHERE Id = @playerId;", conn, tx);
            cmd.Parameters.AddWithValue("@dec", bothEqual ? DrawPoints : WinPoints);
            cmd.Parameters.AddWithValue("@playerId", player.Id);
            cmd.ExecuteNonQuery();
        }

        /// <summary>
        /// Sieger +2, Verlierer -2 (begrenzt auf 1..50). Liefert die tatsächlich angewendete Änderung je Spieler-Id,
        /// damit sie beim Umsetzen des Ergebnisses exakt zurückgenommen werden kann.
        /// </summary>
        public static Dictionary<int, int> SetStrengthForPlayer(Matches match, int winnerTeamId, bool bothEqual,
            SqliteConnection conn, SqliteTransaction tx)
        {
            var applied = new Dictionary<int, int>();

            // Unentschieden: Stärke bleibt
            if (bothEqual)
                return applied;

            Team winningTeam = winnerTeamId == match.TeamA.Id ? match.TeamA : match.TeamB;
            Team loserTeam = winnerTeamId != match.TeamA.Id ? match.TeamA : match.TeamB;

            foreach (var player in new[] { winningTeam.PlayerA, winningTeam.PlayerB })
                applied[player.Id] = ChangeStrength(player.Id, +StrengthStep, conn, tx);

            foreach (var player in new[] { loserTeam.PlayerA, loserTeam.PlayerB })
                applied[player.Id] = ChangeStrength(player.Id, -StrengthStep, conn, tx);

            return applied;
        }

        /// <summary>Nimmt zuvor gespeicherte Stärke-Änderungen exakt zurück.</summary>
        public static void RevertStrengthChanges(Dictionary<int, int> appliedChanges, SqliteConnection conn, SqliteTransaction tx)
        {
            foreach (var (playerId, delta) in appliedChanges)
                ChangeStrength(playerId, -delta, conn, tx);
        }

        /// <summary>Fallback für Ergebnisse ohne gespeicherte Änderungen (z. B. aus der WinForms-Version): pauschal ±2 zurück.</summary>
        public static void ResetStrengthsOfPlayers(int oldWinnerTeamId, Matches match, SqliteConnection conn, SqliteTransaction tx)
        {
            Team oldWinningTeam = oldWinnerTeamId == match.TeamA.Id ? match.TeamA : match.TeamB;
            Team oldLoserTeam = oldWinnerTeamId == match.TeamA.Id ? match.TeamB : match.TeamA;

            foreach (var player in new[] { oldWinningTeam.PlayerA, oldWinningTeam.PlayerB })
            {
                using var cmd = Command("UPDATE Players SET Strength = MAX(Strength - 2, 1) WHERE Id = @playerId;", conn, tx);
                cmd.Parameters.AddWithValue("@playerId", player.Id);
                cmd.ExecuteNonQuery();
            }

            foreach (var player in new[] { oldLoserTeam.PlayerA, oldLoserTeam.PlayerB })
            {
                using var cmd = Command("UPDATE Players SET Strength = MIN(Strength + 2, 50) WHERE Id = @playerId;", conn, tx);
                cmd.Parameters.AddWithValue("@playerId", player.Id);
                cmd.ExecuteNonQuery();
            }
        }

        public static void SetStrengthChanges(int roundId, int courtId, Dictionary<int, int> appliedChanges,
            SqliteConnection conn, SqliteTransaction tx)
        {
            using var cmd = Command("UPDATE RoundMatches SET StrengthChanges = @changes WHERE RoundId = @roundId AND CourtId = @courtId;", conn, tx);
            cmd.Parameters.AddWithValue("@changes", JsonSerializer.Serialize(appliedChanges));
            cmd.Parameters.AddWithValue("@roundId", roundId);
            cmd.Parameters.AddWithValue("@courtId", courtId);
            cmd.ExecuteNonQuery();
        }

        /// <summary>Gespeicherte Stärke-Änderungen eines Feldes, oder null wenn keine gespeichert sind (z. B. Ergebnis aus der WinForms-Version).</summary>
        public static Dictionary<int, int>? GetStrengthChanges(int roundId, int courtId, SqliteConnection conn, SqliteTransaction tx)
        {
            using var cmd = Command("SELECT StrengthChanges FROM RoundMatches WHERE RoundId = @roundId AND CourtId = @courtId;", conn, tx);
            cmd.Parameters.AddWithValue("@roundId", roundId);
            cmd.Parameters.AddWithValue("@courtId", courtId);

            object? result = cmd.ExecuteScalar();
            if (result is not string json || string.IsNullOrWhiteSpace(json))
                return null;

            return JsonSerializer.Deserialize<Dictionary<int, int>>(json);
        }

        public const int MinStrength = 1;
        public const int MaxStrength = 50;
        private const int StrengthStep = 2;



        /// <summary>Ändert die Stärke um <paramref name="delta"/> (begrenzt auf 1..50) und liefert die tatsächliche Änderung.</summary>
        private static int ChangeStrength(int playerId, int delta, SqliteConnection conn, SqliteTransaction tx)
        {
            using var read = new SqliteCommand("SELECT Strength FROM Players WHERE Id = @id;", conn, tx);
            read.Parameters.AddWithValue("@id", playerId);
            object? result = read.ExecuteScalar();
            if (result == null || result == DBNull.Value)
                return 0;

            int oldStrength = Convert.ToInt32(result);
            int newStrength = Math.Clamp(oldStrength + delta, MinStrength, MaxStrength);

            using var write = new SqliteCommand("UPDATE Players SET Strength = @strength WHERE Id = @id;", conn, tx);
            write.Parameters.AddWithValue("@strength", newStrength);
            write.Parameters.AddWithValue("@id", playerId);
            write.ExecuteNonQuery();

            return newStrength - oldStrength;
        }

        /// <summary>
        /// Legt die Spalte RoundMatches.StrengthChanges an, falls sie fehlt (nur WPF-Version).
        /// Die WinForms-Version liest/schreibt nur explizite Spalten und ist davon nicht betroffen.
        /// </summary>
        public static void EnsureSchema()
        {
            using var conn = GetConnection();
            conn.Open();

            AddColumnIfMissing(conn, "RoundMatches", "StrengthChanges", "TEXT");

            // merkt sich, welche Runden Stärkerunden waren (Stärkste gegen Stärkste), siehe RoundPlanner
            AddColumnIfMissing(conn, "Rounds", "IsStrengthRound", "INTEGER NOT NULL DEFAULT 0");

            // Stechen um die Plätze 1–3 (siehe PlayoffPlanner); eigene Wertung, unabhängig von den normalen Runden
            using var createPlayoff = new SqliteCommand(@"
                CREATE TABLE IF NOT EXISTS PlayoffMatches (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Round INTEGER NOT NULL,
                    Court INTEGER NOT NULL,
                    GroupPlace INTEGER NOT NULL,
                    ContenderAId INTEGER NOT NULL,
                    PartnerAId INTEGER NOT NULL,
                    ContenderBId INTEGER NOT NULL,
                    PartnerBId INTEGER NOT NULL,
                    TeamBHasContender INTEGER NOT NULL DEFAULT 1,
                    Started INTEGER NOT NULL DEFAULT 0,
                    ScoreA INTEGER,
                    ScoreB INTEGER
                );", conn);
            createPlayoff.ExecuteNonQuery();

            AddColumnIfMissing(conn, "Tournament", "PlayoffMinutes", "INTEGER");
            AddColumnIfMissing(conn, "Tournament", "PauseMinutes", "INTEGER");
            AddColumnIfMissing(conn, "Tournament", "Courts", "INTEGER");

            // Rundenmusik aus einem frei gewählten Ordner (siehe AudioPlaylist)
            using var createAudio = new SqliteCommand(@"
                CREATE TABLE IF NOT EXISTS AudioSettings (
                    Id INTEGER PRIMARY KEY CHECK (Id = 1),
                    Folder TEXT
                );
                CREATE TABLE IF NOT EXISTS AudioTracks (
                    FileName TEXT PRIMARY KEY,
                    SortOrder INTEGER NOT NULL,
                    Enabled INTEGER NOT NULL DEFAULT 1
                );", conn);
            createAudio.ExecuteNonQuery();

            // frei wählbarer Start- und Stop-Sound (leer = kein Ton)
            AddColumnIfMissing(conn, "AudioSettings", "StartSound", "TEXT");
            AddColumnIfMissing(conn, "AudioSettings", "StopSound", "TEXT");

            // Rundenmusik: 0 = je Runde eine Datei aus dem Ordner, 1 = eine Datei für alle Runden (wird fortgesetzt)
            AddColumnIfMissing(conn, "AudioSettings", "MusicMode", "INTEGER NOT NULL DEFAULT 0");
            AddColumnIfMissing(conn, "AudioSettings", "SingleMusicFile", "TEXT");
            AddColumnIfMissing(conn, "AudioSettings", "SingleMusicPosition", "REAL NOT NULL DEFAULT 0");

            // Startverzögerung in Sekunden: nach „Start“ läuft erst ein Countdown, dann Start-Sound/Musik und Spielzeit
            AddColumnIfMissing(conn, "AudioSettings", "StartDelaySeconds", "INTEGER NOT NULL DEFAULT 0");

            // wer in welcher Runde ausgesetzt hat und ob es dafür Punkte gab (siehe TournamentService.StartRound)
            using var createSkipLog = new SqliteCommand(@"
                CREATE TABLE IF NOT EXISTS SkipLog (
                    Round INTEGER NOT NULL,
                    PlayerId INTEGER NOT NULL,
                    Compensated INTEGER NOT NULL DEFAULT 0,
                    PRIMARY KEY (Round, PlayerId)
                );", conn);
            createSkipLog.ExecuteNonQuery();

            // Spieler, die in der Hauptansicht als ausgeschieden markiert wurden (zusätzlich zu Players.Disabled = 1)
            using var createRetired = new SqliteCommand(
                "CREATE TABLE IF NOT EXISTS RetiredPlayers (PlayerId INTEGER PRIMARY KEY);", conn);
            createRetired.ExecuteNonQuery();
        }

        // ---------------------------------------------------------------- Ausgeschiedene Spieler

        /// <summary>
        /// Spieler als ausgeschieden markieren (deaktivieren) bzw. wieder mitspielen lassen.
        /// Punkte, Stärke und Verlauf bleiben unverändert.
        /// </summary>
        public static void SetPlayerRetired(int playerId, bool retired)
        {
            using var conn = GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();

            using var update = new SqliteCommand("UPDATE Players SET Disabled = @disabled WHERE Id = @id;", conn, tx);
            update.Parameters.AddWithValue("@disabled", retired ? 1 : 0);
            update.Parameters.AddWithValue("@id", playerId);
            update.ExecuteNonQuery();

            using var mark = new SqliteCommand(retired
                ? "INSERT OR IGNORE INTO RetiredPlayers (PlayerId) VALUES (@id);"
                : "DELETE FROM RetiredPlayers WHERE PlayerId = @id;", conn, tx);
            mark.Parameters.AddWithValue("@id", playerId);
            mark.ExecuteNonQuery();

            tx.Commit();
        }

        /// <summary>
        /// Im laufenden Turnier ausgeschiedene Spieler: deaktiviert und entweder in der Hauptansicht so markiert
        /// oder (bei Deaktivieren über die Spieler-Tabelle) in diesem Turnier schon gespielt bzw. ausgesetzt.
        /// Deaktivierte Spieler, die am Turnier gar nicht teilgenommen haben, gehören nicht dazu.
        /// </summary>
        public static List<Player> GetRetiredPlayers()
        {
            var list = new List<Player>();

            using var conn = GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand(@"
                SELECT Id, Name FROM Players
                WHERE Disabled = 1
                  AND (Id IN (SELECT PlayerId FROM RetiredPlayers)
                    OR Id IN (SELECT PlayerAId FROM PlayedTogether)
                    OR Id IN (SELECT PlayerBId FROM PlayedTogether)
                    OR Id IN (SELECT PlayerId FROM SkipLog))
                ORDER BY Name;", conn);
            using var reader = cmd.ExecuteReader();

            while (reader.Read())
                list.Add(new Player { Id = reader.GetInt32(0), Name = reader.GetString(1), Disabled = 1 });

            return list;
        }

        // ---------------------------------------------------------------- Aussetzer-Protokoll

        /// <summary>Wie oft jeder Spieler im laufenden Turnier schon ausgesetzt hat (gestartete Runden).</summary>
        public static Dictionary<int, int> GetSkipCounts()
        {
            var counts = new Dictionary<int, int>();
            using var conn = GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand("SELECT PlayerId, COUNT(*) FROM SkipLog GROUP BY PlayerId;", conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                counts[reader.GetInt32(0)] = reader.GetInt32(1);
            return counts;
        }

        /// <summary>
        /// Neues Turnier: alles aus dem alten Turnier löschen bzw. zurücksetzen, in einer Transaktion (bei einem Fehler
        /// bleibt das alte Turnier unverändert). Gilt für alle Spieler, auch für deaktivierte.
        /// Bleibt erhalten: Spieler (Name, Geschlecht, Start-Stärke, deaktiviert), Musik- und Sound-Einstellungen.
        /// </summary>
        /// <param name="reactivatePlayerIds">Im alten Turnier ausgeschiedene Spieler, die wieder mitspielen sollen.</param>
        public static void StartNewTournament(int numberOfRounds, int minutesPerRound, IEnumerable<int> reactivatePlayerIds, int? pauseMinutes = null,
            int? courts = null)
        {
            RunInTransaction((conn, tx) =>
            {
                foreach (int id in reactivatePlayerIds)
                {
                    using var reactivate = Command("UPDATE Players SET Disabled = 0 WHERE Id = @id;", conn, tx);
                    reactivate.Parameters.AddWithValue("@id", id);
                    reactivate.ExecuteNonQuery();
                }

                using (var clear = Command(@"
                    DELETE FROM RoundMatches;
                    DELETE FROM Rounds;
                    DELETE FROM PlayedTogether;
                    DELETE FROM PlayedAgainst;
                    DELETE FROM PlayoffMatches;
                    DELETE FROM SkipLog;
                    DELETE FROM RetiredPlayers;
                    DELETE FROM sqlite_sequence
                     WHERE name IN ('Rounds', 'RoundMatches', 'PlayedTogether', 'PlayedAgainst', 'PlayoffMatches');", conn, tx))
                    clear.ExecuteNonQuery();

                // Zähler auf 0, Stärke auf die Start-Stärke; fehlt die Start-Stärke, gilt ab jetzt die aktuelle Stärke als Start
                using (var players = Command(@"
                    UPDATE Players
                       SET Points = 0,
                           SkippedTime = 0,
                           PlayedMatches = 0,
                           StrengthOrigin = COALESCE(StrengthOrigin, Strength),
                           Strength = COALESCE(StrengthOrigin, Strength);", conn, tx))
                    players.ExecuteNonQuery();

                // neues Turnier: die Datei für alle Runden beginnt wieder von vorn
                using (var music = Command("UPDATE AudioSettings SET SingleMusicPosition = 0;", conn, tx))
                    music.ExecuteNonQuery();

                using var tournament = Command(@"
                    DELETE FROM Tournament;
                    INSERT INTO Tournament (Id, NumberOfRounds, ActualRound, LenghtOfRound, PlayoffMinutes, PauseMinutes, Courts)
                    VALUES (1, @rounds, 0, @minutes, NULL, @pause, @courts);", conn, tx);
                tournament.Parameters.AddWithValue("@courts", (object?)courts ?? DBNull.Value);
                tournament.Parameters.AddWithValue("@rounds", numberOfRounds);
                tournament.Parameters.AddWithValue("@pause", (object?)pauseMinutes ?? DBNull.Value);
                tournament.Parameters.AddWithValue("@minutes", minutesPerRound);
                tournament.ExecuteNonQuery();
            });
        }

        /// <summary>
        /// „Daten löschen“: entfernt alles, was zu Turnieren gehört – Spieler, Turnier, Runden, Paarungen (wer mit/gegen
        /// wen gespielt hat), Aussetzer, Ausgeschiedene, Stechen – sowie die Musik-Einstellungen (Ordner, Reihenfolge,
        /// Start-/Stop-Sound) und alle Sicherungen im Ordner „Backups“. Danach wird die Datei verdichtet (VACUUM), damit
        /// gelöschte Daten auch nicht mehr in freien Seiten der Datei stehen. Bleiben: Tabellenstruktur und feste
        /// Stammdaten (Spielerklassen, Mindestrunden-Tabelle). Zweck: die Software mit sauberer Datenbank weitergeben.
        /// </summary>
        /// <returns>Anzahl der gelöschten Sicherungsdateien.</returns>
        public static int DeleteAllData()
        {
            RunInTransaction((conn, tx) =>
            {
                using var clear = Command(@"
                    DELETE FROM RoundMatches;
                    DELETE FROM Rounds;
                    DELETE FROM PlayedTogether;
                    DELETE FROM PlayedAgainst;
                    DELETE FROM PlayoffMatches;
                    DELETE FROM SkipLog;
                    DELETE FROM RetiredPlayers;
                    DELETE FROM Tournament;
                    DELETE FROM Players;
                    DELETE FROM AudioTracks;
                    DELETE FROM AudioSettings;
                    DELETE FROM sqlite_sequence
                     WHERE name IN ('Rounds', 'RoundMatches', 'PlayedTogether', 'PlayedAgainst', 'PlayoffMatches', 'Players');", conn, tx);
                clear.ExecuteNonQuery();
            });

            using (var conn = GetConnection())
            {
                conn.Open();
                using var vacuum = new SqliteCommand("VACUUM;", conn);
                vacuum.ExecuteNonQuery();
            }

            int deleted = 0;
            if (Directory.Exists(BackupFolder))
            {
                foreach (var file in Directory.GetFiles(BackupFolder, "tournament_*.db"))
                {
                    File.Delete(file);
                    deleted++;
                }

                if (!Directory.EnumerateFileSystemEntries(BackupFolder).Any())
                    Directory.Delete(BackupFolder);
            }

            return deleted;
        }

        /// <summary>
        /// Kommt der Spieler im laufenden Turnier vor (gespielt, ausgesetzt oder im Stechen)?
        /// Solche Spieler dürfen weder gelöscht noch umbenannt werden: die gespeicherten Runden verweisen auf sie.
        /// </summary>
        public static bool IsPlayerInTournament(int playerId)
        {
            EnsureSchema();

            using var conn = GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand(@"
                SELECT (SELECT COUNT(*) FROM PlayedTogether WHERE PlayerAId = @id OR PlayerBId = @id)
                     + (SELECT COUNT(*) FROM PlayedAgainst WHERE PlayerAId = @id OR PlayerBId = @id)
                     + (SELECT COUNT(*) FROM SkipLog WHERE PlayerId = @id)
                     + (SELECT COUNT(*) FROM PlayoffMatches
                        WHERE ContenderAId = @id OR PartnerAId = @id OR ContenderBId = @id OR PartnerBId = @id);", conn);
            cmd.Parameters.AddWithValue("@id", playerId);
            return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }

        // ---------------------------------------------------------------- Rundenmusik

        /// <summary>Start- und Stop-Sound (vollständige Pfade; null = nicht gewählt).</summary>
        public static (string? StartSound, string? StopSound) GetSignalSounds()
        {
            using var conn = GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand("SELECT StartSound, StopSound FROM AudioSettings WHERE Id = 1;", conn);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
                return (null, null);

            string? Text(int i) => reader.IsDBNull(i) || string.IsNullOrWhiteSpace(reader.GetString(i)) ? null : reader.GetString(i);
            return (Text(0), Text(1));
        }

        /// <summary>Start- bzw. Stop-Sound speichern (null = Auswahl aufheben).</summary>
        public static void SaveSignalSound(bool startSound, string? filePath)
        {
            using var conn = GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();

            using (var ensure = new SqliteCommand("INSERT OR IGNORE INTO AudioSettings (Id) VALUES (1);", conn, tx))
                ensure.ExecuteNonQuery();

            string column = startSound ? "StartSound" : "StopSound";
            using (var cmd = new SqliteCommand($"UPDATE AudioSettings SET {column} = @path WHERE Id = 1;", conn, tx))
            {
                cmd.Parameters.AddWithValue("@path", (object?)filePath ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        /// <summary>
        /// Einstellungen für „eine Datei für alle Runden“: Modus (true = eine Datei), die Datei (vollständiger Pfad)
        /// und die Stelle in Sekunden, an der die nächste Runde weiterspielt.
        /// </summary>
        public static (bool SingleFileMode, string? File, double Position) GetSingleMusic()
        {
            using var conn = GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand(
                "SELECT MusicMode, SingleMusicFile, SingleMusicPosition FROM AudioSettings WHERE Id = 1;", conn);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
                return (false, null, 0);

            string? file = reader.IsDBNull(1) || string.IsNullOrWhiteSpace(reader.GetString(1)) ? null : reader.GetString(1);
            return (!reader.IsDBNull(0) && reader.GetInt32(0) == 1, file, reader.IsDBNull(2) ? 0 : reader.GetDouble(2));
        }

        /// <summary>Startverzögerung in Sekunden (0 = die Runde startet sofort).</summary>
        public static int GetStartDelaySeconds()
        {
            using var conn = GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand("SELECT StartDelaySeconds FROM AudioSettings WHERE Id = 1;", conn);
            object? result = cmd.ExecuteScalar();
            return result == null || result == DBNull.Value ? 0 : Convert.ToInt32(result);
        }

        public static void SaveStartDelaySeconds(int seconds) =>
            UpdateAudioSetting("StartDelaySeconds = @v", Math.Max(0, seconds));

        public static void SaveMusicMode(bool singleFileMode) =>
            UpdateAudioSetting("MusicMode = @v", singleFileMode ? 1 : 0);

        /// <summary>Datei für alle Runden wählen (null = keine); die Wiedergabe beginnt dann wieder von vorn.</summary>
        public static void SaveSingleMusicFile(string? filePath) =>
            UpdateAudioSetting("SingleMusicFile = @v, SingleMusicPosition = 0", (object?)filePath ?? DBNull.Value);

        /// <summary>Stelle (Sekunden), an der die nächste Runde die Datei für alle Runden fortsetzt.</summary>
        public static void SaveSingleMusicPosition(double seconds) =>
            UpdateAudioSetting("SingleMusicPosition = @v", Math.Max(0, seconds));

        private static void UpdateAudioSetting(string assignment, object value)
        {
            using var conn = GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();
            using (var ensure = new SqliteCommand("INSERT OR IGNORE INTO AudioSettings (Id) VALUES (1);", conn, tx))
                ensure.ExecuteNonQuery();
            using (var cmd = new SqliteCommand($"UPDATE AudioSettings SET {assignment} WHERE Id = 1;", conn, tx))
            {
                cmd.Parameters.AddWithValue("@v", value);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }

        /// <summary>Gewählter Musikordner (null = keiner gewählt, dann läuft kein Ton).</summary>
        public static string? GetAudioFolder()
        {
            using var conn = GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand("SELECT Folder FROM AudioSettings WHERE Id = 1;", conn);
            object? result = cmd.ExecuteScalar();
            return result == null || result == DBNull.Value ? null : Convert.ToString(result);
        }

        /// <summary>Gespeicherte Dateien der Rundenmusik in ihrer Reihenfolge.</summary>
        public static List<AudioTrack> LoadAudioTracks()
        {
            var tracks = new List<AudioTrack>();

            using var conn = GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand("SELECT FileName, Enabled FROM AudioTracks ORDER BY SortOrder;", conn);
            using var reader = cmd.ExecuteReader();

            while (reader.Read())
                tracks.Add(new AudioTrack(reader.GetString(0), reader.GetInt32(1) == 1));

            return tracks;
        }

        /// <summary>Speichert Ordner und Reihenfolge/Auswahl der Dateien (ersetzt den bisherigen Stand).</summary>
        public static void SaveAudioPlaylist(string? folder, IReadOnlyList<AudioTrack> tracks)
        {
            using var conn = GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();

            using (var cmd = new SqliteCommand(@"
                INSERT INTO AudioSettings (Id, Folder) VALUES (1, @folder)
                ON CONFLICT(Id) DO UPDATE SET Folder = excluded.Folder;", conn, tx))
            {
                cmd.Parameters.AddWithValue("@folder", (object?)folder ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            }

            new SqliteCommand("DELETE FROM AudioTracks;", conn, tx).ExecuteNonQuery();

            for (int i = 0; i < tracks.Count; i++)
            {
                using var cmd = new SqliteCommand(
                    "INSERT INTO AudioTracks (FileName, SortOrder, Enabled) VALUES (@name, @order, @enabled);", conn, tx);
                cmd.Parameters.AddWithValue("@name", tracks[i].FileName);
                cmd.Parameters.AddWithValue("@order", i);
                cmd.Parameters.AddWithValue("@enabled", tracks[i].Enabled ? 1 : 0);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        // ---------------------------------------------------------------- Stechen

        /// <summary>Speichert den Spielplan des Stechens (ersetzt ein vorhandenes) und die Spieldauer.</summary>
        public static void SavePlayoff(List<PlayoffMatch> matches, int minutes)
        {
            using var conn = GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();

            new SqliteCommand("DELETE FROM PlayoffMatches;", conn, tx).ExecuteNonQuery();

            foreach (var m in matches)
            {
                using var cmd = new SqliteCommand(@"
                    INSERT INTO PlayoffMatches
                        (Round, Court, GroupPlace, ContenderAId, PartnerAId, ContenderBId, PartnerBId, TeamBHasContender)
                    VALUES (@round, @court, @place, @a1, @a2, @b1, @b2, @bContender);
                    SELECT last_insert_rowid();", conn, tx);
                cmd.Parameters.AddWithValue("@round", m.Round);
                cmd.Parameters.AddWithValue("@court", m.Court);
                cmd.Parameters.AddWithValue("@place", m.GroupPlace);
                cmd.Parameters.AddWithValue("@a1", m.ContenderA.Id);
                cmd.Parameters.AddWithValue("@a2", m.PartnerA.Id);
                cmd.Parameters.AddWithValue("@b1", m.ContenderB.Id);
                cmd.Parameters.AddWithValue("@b2", m.PartnerB.Id);
                cmd.Parameters.AddWithValue("@bContender", m.TeamBHasContender ? 1 : 0);
                m.Id = Convert.ToInt32(cmd.ExecuteScalar());
            }

            using var cmdMinutes = new SqliteCommand("UPDATE Tournament SET PlayoffMinutes = @minutes;", conn, tx);
            cmdMinutes.Parameters.AddWithValue("@minutes", minutes);
            cmdMinutes.ExecuteNonQuery();

            tx.Commit();
        }

        /// <summary>Lädt das gespeicherte Stechen (leer, wenn es keines gibt) samt Kennzeichen, welche Runden gestartet wurden.</summary>
        public static (List<PlayoffMatch> Matches, HashSet<int> StartedRounds, int Minutes) LoadPlayoff(IReadOnlyDictionary<int, Player> playersById)
        {
            var matches = new List<PlayoffMatch>();
            var started = new HashSet<int>();
            int minutes = 0;

            using var conn = GetConnection();
            conn.Open();

            using (var cmd = new SqliteCommand(@"
                SELECT Id, Round, Court, GroupPlace, ContenderAId, PartnerAId, ContenderBId, PartnerBId,
                       TeamBHasContender, Started, ScoreA, ScoreB
                FROM PlayoffMatches
                ORDER BY Round, Court;", conn))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    // Spieler wurde inzwischen gelöscht → Stechen ist nicht mehr gültig
                    if (!playersById.TryGetValue(reader.GetInt32(4), out var a1) || !playersById.TryGetValue(reader.GetInt32(5), out var a2) ||
                        !playersById.TryGetValue(reader.GetInt32(6), out var b1) || !playersById.TryGetValue(reader.GetInt32(7), out var b2))
                        return (new List<PlayoffMatch>(), new HashSet<int>(), 0);

                    matches.Add(new PlayoffMatch
                    {
                        Id = reader.GetInt32(0),
                        Round = reader.GetInt32(1),
                        Court = reader.GetInt32(2),
                        GroupPlace = reader.GetInt32(3),
                        ContenderA = a1,
                        PartnerA = a2,
                        ContenderB = b1,
                        PartnerB = b2,
                        TeamBHasContender = reader.GetInt32(8) == 1,
                        ScoreA = reader.IsDBNull(10) ? null : reader.GetInt32(10),
                        ScoreB = reader.IsDBNull(11) ? null : reader.GetInt32(11)
                    });

                    if (reader.GetInt32(9) == 1)
                        started.Add(reader.GetInt32(1));
                }
            }

            using (var cmd = new SqliteCommand("SELECT PlayoffMinutes FROM Tournament LIMIT 1;", conn))
            {
                object? result = cmd.ExecuteScalar();
                if (result != null && result != DBNull.Value)
                    minutes = Convert.ToInt32(result);
            }

            return (matches, started, minutes);
        }

        public static void SetPlayoffRoundStarted(int round)
        {
            using var conn = GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand("UPDATE PlayoffMatches SET Started = 1 WHERE Round = @round;", conn);
            cmd.Parameters.AddWithValue("@round", round);
            cmd.ExecuteNonQuery();
        }

        public static void SetPlayoffScore(int matchId, int scoreA, int scoreB)
        {
            using var conn = GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand("UPDATE PlayoffMatches SET ScoreA = @a, ScoreB = @b WHERE Id = @id;", conn);
            cmd.Parameters.AddWithValue("@a", scoreA);
            cmd.Parameters.AddWithValue("@b", scoreB);
            cmd.Parameters.AddWithValue("@id", matchId);
            cmd.ExecuteNonQuery();
        }

        public static void ClearPlayoff()
        {
            using var conn = GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand("DELETE FROM PlayoffMatches;", conn);
            cmd.ExecuteNonQuery();
        }

        private static void AddColumnIfMissing(SqliteConnection conn, string table, string column, string definition)
        {
            using var check = new SqliteCommand($"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}';", conn);
            if (Convert.ToInt32(check.ExecuteScalar()) > 0)
                return;

            using var alter = new SqliteCommand($"ALTER TABLE {table} ADD COLUMN {column} {definition};", conn);
            alter.ExecuteNonQuery();
        }

        /// <summary>Nummer der letzten Stärkerunde des laufenden Turniers (0 = noch keine).</summary>
        public static int GetLastStrengthRound()
        {
            using var conn = GetConnection();
            conn.Open();

            using var cmd = new SqliteCommand("SELECT MAX(RoundNumber) FROM Rounds WHERE IsStrengthRound = 1;", conn);
            object? result = cmd.ExecuteScalar();

            return result == null || result == DBNull.Value ? 0 : Convert.ToInt32(result);
        }

        /// <summary>Alle bisherigen Partner-Paarungen inkl. Runde (für die Auslosung).</summary>
        public static List<PairMeeting> LoadPartnerMeetings() => LoadMeetings("PlayedTogether");

        /// <summary>Alle bisherigen Gegner-Paarungen inkl. Runde (für die Auslosung).</summary>
        public static List<PairMeeting> LoadOpponentMeetings() => LoadMeetings("PlayedAgainst");

        private static List<PairMeeting> LoadMeetings(string table)
        {
            var list = new List<PairMeeting>();

            using var conn = GetConnection();
            conn.Open();

            using var cmd = new SqliteCommand($"SELECT PlayerAId, PlayerBId, Round FROM {table};", conn);
            using var reader = cmd.ExecuteReader();

            while (reader.Read())
                list.Add(new PairMeeting(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2)));

            return list;
        }





        public static void ClearSkippeds()
        {
            using var conn = GetConnection();
            conn.Open();

            using var tx = conn.BeginTransaction();

            try
            {
                // SQL: subtract, but do NOT allow negative values
                string sql = @"
                    UPDATE Players
                    SET SkippedTime = 0;
                ";

                using var cmd = new SqliteCommand(sql, conn, tx);
                cmd.ExecuteNonQuery();

                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }

        public static bool HasAllPlayersSkippedOneTime()
        {
            using var conn = GetConnection();
            conn.Open();

            string sql = @"
                SELECT count(*)
                FROM Players
                WHERE SkippedTime = 0 AND (Disabled IS NULL OR Disabled = 0);
            ";

            using var cmd = new SqliteCommand(sql, conn);
            object? result = cmd.ExecuteScalar();

            if (result == null || result == DBNull.Value)
                return false;

            int countNotSkipped = Convert.ToInt32(result);

            if (countNotSkipped < 1)
            {
                return true;
            }
            else
            {
                return false;
            }
        }

        
        

        public static int GetCountOfActivePlayers()
        {
            using var conn = GetConnection();
            conn.Open();

            string sql = @"
                SELECT count(*)
                FROM Players
                WHERE Disabled != 1 OR Disabled IS NULL;
            ";

            using var cmd = new SqliteCommand(sql, conn);

            object? result = cmd.ExecuteScalar();

            if (result != null && result != DBNull.Value)
            {
                return Convert.ToInt32(result);
            }

            return 0;
        }

        
        public static int GetNumberOfround(int countOfPlayers)
        {
            using var conn = GetConnection();
            conn.Open();

            string sql = @"
                SELECT MinRoundToPlay
                FROM MinRoundsPlay
                WHERE CountOfPlayers = @countOfPlayers;
            ";

            using var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@countOfPlayers", countOfPlayers);

            object? result = cmd.ExecuteScalar();

            if (result != null && result != DBNull.Value)
            {
                return Convert.ToInt32(result);
            }

            return 0;
        }

        public static bool HavePlayedTogether(int playerAId, int playerBId)
        {
            var (a, b) = playerAId < playerBId
                ? (playerAId, playerBId)
                : (playerBId, playerAId);

            using var conn = GetConnection();
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT 1 
                FROM PlayedTogether
                WHERE PlayerAId = @a 
                  AND PlayerBId = @b
                LIMIT 1";

            cmd.Parameters.AddWithValue("@a", a);
            cmd.Parameters.AddWithValue("@b", b);

            return cmd.ExecuteScalar() != null;
        }

        public static void SavePlayedTogether(List<Team> teams, int round)
        {
            using var conn = GetConnection();
            conn.Open();

            using var tx = conn.BeginTransaction();

            foreach (var team in teams)
            {
                var (a, b) = team.PlayerA.Id < team.PlayerB.Id
                    ? (team.PlayerA.Id, team.PlayerB.Id)
                    : (team.PlayerB.Id, team.PlayerA.Id);

                var cmd = conn.CreateCommand();
                cmd.CommandText = @"
            INSERT INTO PlayedTogether (PlayerAId, PlayerBId, Round)
            VALUES (@a, @b, @round)";

                cmd.Parameters.AddWithValue("@a", a);
                cmd.Parameters.AddWithValue("@b", b);
                cmd.Parameters.AddWithValue("@round", round);

                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        public static HashSet<(int, int)> LoadPlayedTogether()
        {
            var set = new HashSet<(int, int)>();

            using var conn = GetConnection();
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT PlayerAId, PlayerBId FROM PlayedTogether";

            using var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                set.Add((reader.GetInt32(0), reader.GetInt32(1)));
            }

            return set;
        }

        public static HashSet<(int, int)> LoadPlayedAgainst()
        {
            var set = new HashSet<(int, int)>();

            using var conn = GetConnection();
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT PlayerAId, PlayerBId FROM PlayedAgainst";

            using var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                set.Add((reader.GetInt32(0), reader.GetInt32(1)));
            }

            return set;
        }

        public static HashSet<(int, int)> LoadLastRoundOpponents(int lastRound)
        {
            var set = new HashSet<(int, int)>();

            using var conn = GetConnection();
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT PlayerAId, PlayerBId 
                FROM PlayedAgainst
                WHERE Round = @round";

            cmd.Parameters.AddWithValue("@round", lastRound);

            using var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                set.Add((reader.GetInt32(0), reader.GetInt32(1)));
            }

            return set;
        }

        public static bool HavePlayedAgainst(int playerAId, int playerBId)
        {
            var (a, b) = playerAId < playerBId
                ? (playerAId, playerBId)
                : (playerBId, playerAId);

            using var conn = GetConnection();
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT 1 
                FROM PlayedAgainst
                WHERE PlayerAId = @a 
                  AND PlayerBId = @b
                LIMIT 1";

            cmd.Parameters.AddWithValue("@a", a);
            cmd.Parameters.AddWithValue("@b", b);

            return cmd.ExecuteScalar() != null;
        }

        public static Tournament? GetTournamentById(int tournamentId)
        {
            using var conn = GetConnection();
            conn.Open();

            string sql = @"
                SELECT Id, NumberOfRounds, ActualRound, LenghtOfRound, PauseMinutes, Courts
                FROM Tournament
                WHERE Id = @id
                LIMIT 1;
            ";

            using var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@id", tournamentId);

            using var reader = cmd.ExecuteReader();

            if (!reader.Read())
                return null;

            return new Tournament
            {
                Id = reader.GetInt32(0),
                NumberOfRounds = reader.GetInt32(1),
                ActualRound =  reader.GetInt32(2),
                LenghtOfRound = reader.GetInt32(3),
                PauseMinutes = reader.IsDBNull(4) ? null : reader.GetInt32(4),
                Courts = reader.IsDBNull(5) ? null : reader.GetInt32(5)
            };
        }

        public static Player GetPlayerByName(string name, SqliteConnection conn)
        {
            string sql = @"SELECT Id, Name, Strength, Gender FROM Players WHERE Name = @name LIMIT 1";

            using var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@name", name);

            using var reader = cmd.ExecuteReader();

            if (!reader.Read())
                throw new Exception($"Player not found: {name}");

            return new Player
            {
                Id = reader.GetInt32(0),
                Name = reader.GetString(1),
                Strength = reader.GetInt32(2),
                Gender = reader.IsDBNull(3) ? null : reader.GetString(3)
            };
        }

        public static List<Player> GetPlayerListByStrength()
        {
            using var conn = GetConnection();
            conn.Open();

            var allPlayers = new List<Player>();

            string sql = @"
                SELECT Id, Name, Strength, StrengthOrigin,
                       Points, PlayedMatches, SkippedTime, Gender, Disabled
                FROM Players
                WHERE Disabled IS NULL OR Disabled = 0;
            ";

            using (var cmd = new SqliteCommand(sql, conn))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    allPlayers.Add(new Player
                    {
                        Id = reader.GetInt32(0),
                        Name = reader.GetString(1),
                        Strength = reader.GetInt32(2),
                        StrengthOrigin = reader.IsDBNull(3) ? null : reader.GetInt32(3),
                        Points = reader.IsDBNull(4) ? null : reader.GetDouble(4),
                        PlayedMatches = reader.IsDBNull(5) ? null : reader.GetInt32(5),
                        SkippedTime = reader.GetInt32(6),
                        Gender = reader.IsDBNull(7) ? null : reader.GetString(7),
                        Disabled = reader.IsDBNull(8) ? null : reader.GetInt32(8)
                    });
                }
            }

            return allPlayers;

        }

        public static List<Matches> GetMatchesByRoundId(int roundId)
        {
            var matches = new List<Matches>();

            using var conn = GetConnection();
            conn.Open();

            string sql = @"
                SELECT MatchId, CourtId, TeamA, TeamB, WinnerTeam
                FROM RoundMatches
                WHERE RoundId = @roundId
                ORDER BY CourtId;
            ";

            using var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@roundId", roundId);

            using var reader = cmd.ExecuteReader();

            int teamIdCounter = 1;

            while (reader.Read())
            {
                int matchId = reader.GetInt32(0);
                string teamAText = reader.GetString(2);
                string teamBText = reader.GetString(3);
                string? winnerText = reader.IsDBNull(4) ? null : reader.GetString(4);

                var teamA = TeamService.ParseTeam(teamAText, teamIdCounter++, conn);
                var teamB = TeamService.ParseTeam(teamBText, teamIdCounter++, conn);

                int? winnerTeamId = null;

                // In der DB steht "TeamA" / "TeamB" / "Both" (siehe SetWinnerTeam)
                switch (winnerText)
                {
                    case "TeamA":
                        winnerTeamId = teamA.Id;
                        break;
                    case "TeamB":
                        winnerTeamId = teamB.Id;
                        break;
                    case "Both":
                        winnerTeamId = Matches.DrawWinnerTeamId;
                        break;
                }

                matches.Add(new Matches
                {
                    Id = matchId,
                    TeamA = teamA,
                    TeamB = teamB,
                    WinnerTeamId = winnerTeamId
                });
            }

            return matches;
        }

        public static List<Player> GetPlayersNotInMatches(List<Matches> matches)
        {
            using var conn = GetConnection();
            conn.Open();

            // 🔹 1. Alle Spieler laden
            var allPlayers = new List<Player>();

            string sql = @"
                SELECT Id, Name, Strength, StrengthOrigin,
                       Points, PlayedMatches, SkippedTime, Gender, Disabled
                FROM Players
                WHERE Disabled IS NULL OR Disabled = 0;
            ";

            using (var cmd = new SqliteCommand(sql, conn))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    allPlayers.Add(new Player
                    {
                        Id = reader.GetInt32(0),
                        Name = reader.GetString(1),
                        Strength = reader.GetInt32(2),
                        StrengthOrigin = reader.IsDBNull(3) ? null : reader.GetInt32(3),
                        Points = reader.IsDBNull(4) ? null : reader.GetDouble(4),
                        PlayedMatches = reader.IsDBNull(5) ? null : reader.GetInt32(5),
                        SkippedTime = reader.GetInt32(6),
                        Gender = reader.IsDBNull(7) ? null : reader.GetString(7),
                        Disabled = reader.IsDBNull(8) ? null : reader.GetInt32(8)
                    });
                }
            }

            // 🔹 2. Spieler-IDs aus Matches sammeln
            var playingPlayerIds = new HashSet<int>();

            foreach (var match in matches)
            {
                playingPlayerIds.Add(match.TeamA.PlayerA.Id);
                playingPlayerIds.Add(match.TeamA.PlayerB.Id);
                playingPlayerIds.Add(match.TeamB.PlayerA.Id);
                playingPlayerIds.Add(match.TeamB.PlayerB.Id);
            }

            // 🔹 3. Differenz bilden
            var result = allPlayers
                .Where(p => !playingPlayerIds.Contains(p.Id))
                .ToList();

            return result;
        }

        public static List<Player> GetPlayersByPointRank(int rank)
        {
            using var conn = GetConnection();
            conn.Open();

            var players = new List<Player>();

            string sql = @"
                SELECT Id, Name, Strength, StrengthOrigin,
                       Points, PlayedMatches, SkippedTime, Gender, Disabled
                FROM Players
                WHERE (Disabled IS NULL OR Disabled = 0)
                  AND COALESCE(Points, 0) = (
                      SELECT DISTINCT COALESCE(Points, 0)
                      FROM Players
                      WHERE (Disabled IS NULL OR Disabled = 0)
                      ORDER BY COALESCE(Points, 0) DESC
                      LIMIT 1 OFFSET @offset
                  );
            ";

            using var cmd = new SqliteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@offset", rank - 1);

            using var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                players.Add(new Player
                {
                    Id = reader.GetInt32(0),
                    Name = reader.GetString(1),
                    Strength = reader.GetInt32(2),
                    StrengthOrigin = reader.IsDBNull(3) ? null : reader.GetInt32(3),
                    Points = reader.IsDBNull(4) ? null : reader.GetDouble(4),
                    PlayedMatches = reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    SkippedTime = reader.GetInt32(6),
                    Gender = reader.IsDBNull(7) ? null : reader.GetString(7),
                    Disabled = reader.IsDBNull(8) ? null : reader.GetInt32(8)
                });
            }

            return players;
        }

    } // Class end

}
