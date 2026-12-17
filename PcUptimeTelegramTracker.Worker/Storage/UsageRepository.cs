using Microsoft.Data.Sqlite;

namespace PcUptimeTelegramTracker.Worker.Storage;

// Persists per-session app CPU usage and session summaries in a local SQLite
// file. No external DB server needed — SQLite is just a single file on disk.
public class UsageRepository
{
    private readonly string _connectionString;

    public UsageRepository()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "PcUptimeTelegramTracker");
        Directory.CreateDirectory(directory);
        var dbPath = Path.Combine(directory, "usage.db");
        _connectionString = $"Data Source={dbPath}";

        Initialize();
    }

    private void Initialize()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
                              CREATE TABLE IF NOT EXISTS Sessions (
                                  Id INTEGER PRIMARY KEY AUTOINCREMENT,
                                  StartTime TEXT NOT NULL,
                                  EndTime TEXT NOT NULL,
                                  AwakeSeconds INTEGER NOT NULL,
                                  SleepSeconds INTEGER NOT NULL,
                                  EndedCleanly INTEGER NOT NULL
                              );

                              CREATE TABLE IF NOT EXISTS AppUsage (
                                  SessionStartTime TEXT NOT NULL,
                                  ProcessName TEXT NOT NULL,
                                  CpuTimeTicks INTEGER NOT NULL,
                                  PRIMARY KEY (SessionStartTime, ProcessName)
                              );

                              CREATE TABLE IF NOT EXISTS SessionSampleCounts (
                                  SessionStartTime TEXT PRIMARY KEY,
                                  SampleCount INTEGER NOT NULL
                              );

                              -- Lock/unlock/logon/logoff moments, recorded live by the
                              -- service (Windows doesn't log lock/unlock by default).
                              -- IsPresent = 1: user logged in and unlocked.
                              CREATE TABLE IF NOT EXISTS PresenceEvents (
                                  Timestamp TEXT NOT NULL,
                                  IsPresent INTEGER NOT NULL
                              );
                              """;
        command.ExecuteNonQuery();

        // Migrations for columns added after the first release.
        // ActiveSamples = number of 60s samples the app was running in (≈ minutes open).
        AddColumnIfMissing(connection, "AppUsage", "ActiveSamples", "INTEGER NOT NULL DEFAULT 0");
        // PresentSeconds = awake time with the user logged in and unlocked; NULL
        // for sessions recorded before presence tracking existed.
        AddColumnIfMissing(connection, "Sessions", "PresentSeconds", "INTEGER NULL");
    }

    private static void AddColumnIfMissing(SqliteConnection connection, string table, string column, string definition)
    {
        using var check = connection.CreateCommand();
        check.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}';";
        if ((long)check.ExecuteScalar()! > 0) return;

        using var add = connection.CreateCommand();
        add.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        add.ExecuteNonQuery();
    }

    public void AddPresenceEvent(DateTime timestamp, bool isPresent)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO PresenceEvents (Timestamp, IsPresent) VALUES ($ts, $present);";
        command.Parameters.AddWithValue("$ts", timestamp.ToString("o"));
        command.Parameters.AddWithValue("$present", isPresent ? 1 : 0);
        command.ExecuteNonQuery();
    }

    // Presence events within [from, to], oldest first.
    public List<(DateTime Timestamp, bool IsPresent)> GetPresenceEvents(DateTime from, DateTime to)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Timestamp, IsPresent FROM PresenceEvents
            WHERE Timestamp >= $from AND Timestamp <= $to
            ORDER BY Timestamp;
            """;
        command.Parameters.AddWithValue("$from", from.ToString("o"));
        command.Parameters.AddWithValue("$to", to.ToString("o"));

        var results = new List<(DateTime, bool)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var timestamp = DateTime.Parse(reader.GetString(0), null, System.Globalization.DateTimeStyles.RoundtripKind);
            results.Add((timestamp, reader.GetInt64(1) == 1));
        }
        return results;
    }

    // Expects one entry per process name per sample (callers aggregate
    // multiple instances first), since each row bumps ActiveSamples by one.
    // Writes an entire sampling round (all process deltas + the sample count
    // increment) in a single connection + transaction — far cheaper than
    // opening/closing a connection per process, per minute.
    public void AddAppUsageBatch(DateTime sessionStartTime, IReadOnlyList<(string ProcessName, TimeSpan Delta)> deltas)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();

        using var upsertAppCommand = connection.CreateCommand();
        upsertAppCommand.Transaction = transaction;
        upsertAppCommand.CommandText = """
            INSERT INTO AppUsage (SessionStartTime, ProcessName, CpuTimeTicks, ActiveSamples)
            VALUES ($sessionStart, $processName, $ticks, 1)
            ON CONFLICT(SessionStartTime, ProcessName)
            DO UPDATE SET CpuTimeTicks = CpuTimeTicks + excluded.CpuTimeTicks,
                          ActiveSamples = ActiveSamples + 1;
            """;
        var sessionStartParam = upsertAppCommand.Parameters.Add("$sessionStart", SqliteType.Text);
        var processNameParam = upsertAppCommand.Parameters.Add("$processName", SqliteType.Text);
        var ticksParam = upsertAppCommand.Parameters.Add("$ticks", SqliteType.Integer);

        var sessionStartText = sessionStartTime.ToString("o");
        foreach (var (processName, delta) in deltas)
        {
            sessionStartParam.Value = sessionStartText;
            processNameParam.Value = processName;
            ticksParam.Value = delta.Ticks;
            upsertAppCommand.ExecuteNonQuery();
        }

        using var sampleCountCommand = connection.CreateCommand();
        sampleCountCommand.Transaction = transaction;
        sampleCountCommand.CommandText = """
            INSERT INTO SessionSampleCounts (SessionStartTime, SampleCount)
            VALUES ($sessionStart, 1)
            ON CONFLICT(SessionStartTime) DO UPDATE SET SampleCount = SampleCount + 1;
            """;
        sampleCountCommand.Parameters.AddWithValue("$sessionStart", sessionStartText);
        sampleCountCommand.ExecuteNonQuery();

        transaction.Commit();
    }

    public int GetSampleCount(DateTime sessionStartTime)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT SampleCount FROM SessionSampleCounts WHERE SessionStartTime = $sessionStart;";
        command.Parameters.AddWithValue("$sessionStart", sessionStartTime.ToString("o"));

        var result = command.ExecuteScalar();
        return result is long count ? (int)count : 0;
    }

    public List<(string ProcessName, TimeSpan CpuTime, int ActiveSamples)> GetTopApps(DateTime sessionStartTime, int count)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ProcessName, CpuTimeTicks, ActiveSamples
            FROM AppUsage
            WHERE SessionStartTime = $sessionStart AND ActiveSamples > 0
            ORDER BY CpuTimeTicks DESC
            LIMIT $count;
            """;
        command.Parameters.AddWithValue("$sessionStart", sessionStartTime.ToString("o"));
        command.Parameters.AddWithValue("$count", count);

        var results = new List<(string, TimeSpan, int)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            results.Add((reader.GetString(0), TimeSpan.FromTicks(reader.GetInt64(1)), reader.GetInt32(2)));
        }
        return results;
    }

    public void SaveSession(DateTime startTime, DateTime endTime, TimeSpan awake, TimeSpan sleep, bool endedCleanly, TimeSpan? present)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Sessions (StartTime, EndTime, AwakeSeconds, SleepSeconds, EndedCleanly, PresentSeconds)
            VALUES ($start, $end, $awake, $sleep, $clean, $present);
            """;
        command.Parameters.AddWithValue("$present", present.HasValue ? (object)(long)present.Value.TotalSeconds : DBNull.Value);
        command.Parameters.AddWithValue("$start", startTime.ToString("o"));
        command.Parameters.AddWithValue("$end", endTime.ToString("o"));
        command.Parameters.AddWithValue("$awake", (long)awake.TotalSeconds);
        command.Parameters.AddWithValue("$sleep", (long)sleep.TotalSeconds);
        command.Parameters.AddWithValue("$clean", endedCleanly ? 1 : 0);
        command.ExecuteNonQuery();
    }

    
    
    public (int SessionCount, TimeSpan Awake, TimeSpan Sleep) GetSessionsSummarySince(DateTime cutoff)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*), COALESCE(SUM(AwakeSeconds), 0), COALESCE(SUM(SleepSeconds), 0)
            FROM Sessions
            WHERE StartTime >= $cutoff;
            """;
        command.Parameters.AddWithValue("$cutoff", cutoff.ToString("o"));

        using var reader = command.ExecuteReader();
        if (reader.Read())
        {
            return (reader.GetInt32(0), TimeSpan.FromSeconds(reader.GetInt64(1)), TimeSpan.FromSeconds(reader.GetInt64(2)));
        }
        return (0, TimeSpan.Zero, TimeSpan.Zero);
    }

    public List<(string ProcessName, TimeSpan CpuTime, int ActiveSamples)> GetTopAppsSince(DateTime cutoff, int count)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ProcessName, SUM(CpuTimeTicks) AS Total, SUM(ActiveSamples)
            FROM AppUsage
            WHERE SessionStartTime >= $cutoff AND ActiveSamples > 0
            GROUP BY ProcessName
            ORDER BY Total DESC
            LIMIT $count;
            """;
        command.Parameters.AddWithValue("$cutoff", cutoff.ToString("o"));
        command.Parameters.AddWithValue("$count", count);

        var results = new List<(string, TimeSpan, int)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            results.Add((reader.GetString(0), TimeSpan.FromTicks(reader.GetInt64(1)), reader.GetInt32(2)));
        }
        return results;
    }

    public int GetTotalSampleCountSince(DateTime cutoff)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(SampleCount), 0) FROM SessionSampleCounts WHERE SessionStartTime >= $cutoff;";
        command.Parameters.AddWithValue("$cutoff", cutoff.ToString("o"));

        var result = command.ExecuteScalar();
        return result is long count ? (int)count : 0;
    }
    
    
    // Keeps the database small — deletes anything older than the cutoff (see Worker.DataRetention).
    public void PruneOlderThan(DateTime cutoff)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM AppUsage WHERE SessionStartTime < $cutoff;
            DELETE FROM Sessions WHERE StartTime < $cutoff;
            DELETE FROM PresenceEvents WHERE Timestamp < $cutoff;
            """;
        command.Parameters.AddWithValue("$cutoff", cutoff.ToString("o"));
        command.ExecuteNonQuery();
    }
    
    public List<(DateTime StartTime, DateTime EndTime, TimeSpan Awake, TimeSpan Sleep, TimeSpan? Present)> GetSessionsSince(DateTime cutoff)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT StartTime, EndTime, AwakeSeconds, SleepSeconds, PresentSeconds
                              FROM Sessions
                              WHERE StartTime >= $cutoff
                              ORDER BY StartTime;
                              """;
        command.Parameters.AddWithValue("$cutoff", cutoff.ToString("o"));

        var results = new List<(DateTime, DateTime, TimeSpan, TimeSpan, TimeSpan?)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var startTime = DateTime.Parse(reader.GetString(0), null, System.Globalization.DateTimeStyles.RoundtripKind);
            var endTime = DateTime.Parse(reader.GetString(1), null, System.Globalization.DateTimeStyles.RoundtripKind);
            var awake = TimeSpan.FromSeconds(reader.GetInt64(2));
            var sleep = TimeSpan.FromSeconds(reader.GetInt64(3));
            TimeSpan? present = reader.IsDBNull(4) ? null : TimeSpan.FromSeconds(reader.GetInt64(4));
            results.Add((startTime, endTime, awake, sleep, present));
        }
        return results;
    }
    
    
}