using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace InsulinBridge.Core;

public sealed class SqliteLogStore : IInjectionStore
{
    private readonly string _connectionString;
    private readonly object _gate = new();

    static SqliteLogStore()
    {
        try
        {
            raw.SetProvider(new SQLite3Provider_sqlite3());
            raw.FreezeProvider();
        }
        catch (InvalidOperationException)
        {
        }
    }

    public SqliteLogStore(string dbPath)
    {
        string fullPath = Path.GetFullPath(dbPath);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 10
        }.ToString();

        InitializeSchema();
    }

    private void InitializeSchema()
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    PRAGMA journal_mode = WAL;
                    PRAGMA synchronous = NORMAL;
                    PRAGMA busy_timeout = 5000;

                    CREATE TABLE IF NOT EXISTS Injections (
                        Id TEXT PRIMARY KEY,
                        TimestampUtcTicks INTEGER NOT NULL,
                        OffsetMinutes INTEGER NOT NULL,
                        Units REAL NOT NULL,
                        DurationHours REAL NOT NULL DEFAULT 5.0,
                        CarbsGrams REAL NOT NULL DEFAULT 0,
                        Purpose TEXT NOT NULL,
                        GlucoseMmol REAL NOT NULL,
                        RecordType TEXT NOT NULL DEFAULT 'insulin inject',
                        DedupeKey TEXT NOT NULL
                    );

                    CREATE UNIQUE INDEX IF NOT EXISTS IX_Injections_DedupeKey
                        ON Injections (DedupeKey);

                    CREATE INDEX IF NOT EXISTS IX_Injections_TimestampUtcTicks
                        ON Injections (TimestampUtcTicks DESC);

                    CREATE TABLE IF NOT EXISTS DailySummaries (
                        DateKey TEXT PRIMARY KEY,
                        DataPointCount INTEGER NOT NULL,
                        InjectionCount INTEGER NOT NULL,
                        CheckpointCount INTEGER NOT NULL,
                        TotalInsulinUnits REAL NOT NULL,
                        UpdatedAtUtcTicks INTEGER NOT NULL
                    );
                    """;
                cmd.ExecuteNonQuery();
            }

            if (!HasColumn(conn, "Injections", "CarbsGrams"))
            {
                using var alter = conn.CreateCommand();
                alter.CommandText = "ALTER TABLE Injections ADD COLUMN CarbsGrams REAL NOT NULL DEFAULT 0;";
                alter.ExecuteNonQuery();
            }
            if (!HasColumn(conn, "Injections", "DurationHours"))
            {
                using var alter = conn.CreateCommand();
                alter.CommandText = "ALTER TABLE Injections ADD COLUMN DurationHours REAL NOT NULL DEFAULT 5.0;";
                alter.ExecuteNonQuery();
            }
            if (!HasColumn(conn, "Injections", "RecordType"))
            {
                using var alter = conn.CreateCommand();
                alter.CommandText = "ALTER TABLE Injections ADD COLUMN RecordType TEXT NOT NULL DEFAULT 'insulin inject';";
                alter.ExecuteNonQuery();
            }
        }
    }

    private static bool HasColumn(SqliteConnection conn, string table, string column)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table});";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public IReadOnlyList<InjectionRecord> LoadAll() => QueryRange(null, null, deduplicate: false);

    public IReadOnlyList<InjectionRecord> QueryRange(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        bool deduplicate = true,
        int bucketMinutes = 5,
        string? recordType = null)
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();

            var sql = """
                SELECT Id, TimestampUtcTicks, OffsetMinutes, Units, DurationHours, CarbsGrams, Purpose, GlucoseMmol, RecordType
                FROM Injections
                WHERE 1 = 1
                """;

            if (from is { } f)
            {
                sql += " AND TimestampUtcTicks >= @fromTicks";
                cmd.Parameters.AddWithValue("@fromTicks", f.ToUniversalTime().UtcDateTime.Ticks);
            }
            if (to is { } t)
            {
                sql += " AND TimestampUtcTicks <= @toTicks";
                cmd.Parameters.AddWithValue("@toTicks", t.ToUniversalTime().UtcDateTime.Ticks);
            }
            if (!string.IsNullOrWhiteSpace(recordType) &&
                !string.Equals(recordType, "all", StringComparison.OrdinalIgnoreCase))
            {
                sql += " AND RecordType = @recordType";
                cmd.Parameters.AddWithValue("@recordType", RecordTypes.Normalize(recordType));
            }

            sql += " ORDER BY TimestampUtcTicks DESC";
            cmd.CommandText = sql;

            var list = new List<InjectionRecord>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var id = Guid.Parse(reader.GetString(0));
                long utcTicks = reader.GetInt64(1);
                int offsetMinutes = reader.GetInt32(2);
                double units = reader.GetDouble(3);
                double durationHours = reader.GetDouble(4);
                double carbs = reader.GetDouble(5);
                string purpose = reader.GetString(6);
                double glucose = reader.GetDouble(7);
                string rType = reader.IsDBNull(8) ? RecordTypes.InsulinInject : RecordTypes.Normalize(reader.GetString(8));

                var utc = new DateTime(utcTicks, DateTimeKind.Utc);
                var ts = new DateTimeOffset(utc).ToOffset(TimeSpan.FromMinutes(offsetMinutes));
                list.Add(new InjectionRecord(id, ts, units, durationHours, carbs, purpose, glucose, rType));
            }

            if (!deduplicate)
                return list;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var deduped = new List<InjectionRecord>(list.Count);
            foreach (var item in list)
            {
                string key = InsulinCalculator.BuildDedupeKey(
                    item.Timestamp, item.Units, item.GlucoseMmol, item.CarbsGrams, bucketMinutes, item.RecordType);
                if (seen.Add(key))
                    deduped.Add(item);
            }
            return deduped;
        }
    }

    public AppendResult AppendDeduplicated(InjectionRecord record, int bucketMinutes = 5)
    {
        lock (_gate)
        {
            var rType = RecordTypes.Normalize(record.RecordType);
            bool isCheckpoint = rType == RecordTypes.Checkpoint;
            var normalized = (record.Id == Guid.Empty ? record with { Id = Guid.NewGuid() } : record) with
            {
                RecordType = rType,
                Units = isCheckpoint ? 0.0 : Math.Max(0.0, record.Units),
                CarbsGrams = isCheckpoint ? 0.0 : Math.Max(0.0, record.CarbsGrams),
                DurationHours = isCheckpoint ? 0.0 : Math.Max(0.0, record.DurationHours)
            };

            string key = InsulinCalculator.BuildDedupeKey(
                normalized.Timestamp, normalized.Units, normalized.GlucoseMmol, normalized.CarbsGrams, bucketMinutes, normalized.RecordType);

            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT OR IGNORE INTO Injections
                    (Id, TimestampUtcTicks, OffsetMinutes, Units, DurationHours, CarbsGrams, Purpose, GlucoseMmol, RecordType, DedupeKey)
                VALUES
                    ($id, $ticks, $offset, $units, $duration, $carbs, $purpose, $glucose, $recordType, $key);
                """;
            cmd.Parameters.AddWithValue("$id", normalized.Id.ToString());
            cmd.Parameters.AddWithValue("$ticks", normalized.Timestamp.ToUniversalTime().UtcDateTime.Ticks);
            cmd.Parameters.AddWithValue("$offset", (int)normalized.Timestamp.Offset.TotalMinutes);
            cmd.Parameters.AddWithValue("$units", normalized.Units);
            cmd.Parameters.AddWithValue("$duration", normalized.DurationHours);
            cmd.Parameters.AddWithValue("$carbs", normalized.CarbsGrams);
            cmd.Parameters.AddWithValue("$purpose", normalized.Purpose ?? string.Empty);
            cmd.Parameters.AddWithValue("$glucose", normalized.GlucoseMmol);
            cmd.Parameters.AddWithValue("$recordType", normalized.RecordType);
            cmd.Parameters.AddWithValue("$key", key);

            int rows = cmd.ExecuteNonQuery();
            if (rows > 0)
            {
                RecomputeDailySummaryInternal(conn, normalized.Timestamp.ToString("yyyy-MM-dd"));
                return new AppendResult(Inserted: true, IsDuplicate: false, Record: normalized);
            }
            return new AppendResult(Inserted: false, IsDuplicate: true, Record: normalized);
        }
    }

    public bool UpdateById(InjectionRecord record)
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            string? oldDateKey = GetDateKeyByIdInternal(conn, record.Id);

            var rType = RecordTypes.Normalize(record.RecordType);
            bool isCheckpoint = rType == RecordTypes.Checkpoint;
            double units = isCheckpoint ? 0.0 : Math.Max(0.0, record.Units);
            double carbs = isCheckpoint ? 0.0 : Math.Max(0.0, record.CarbsGrams);
            double duration = isCheckpoint ? 0.0 : Math.Max(0.0, record.DurationHours);
            string key = InsulinCalculator.BuildDedupeKey(record.Timestamp, units, record.GlucoseMmol, carbs, 5, rType);

            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Injections
                SET TimestampUtcTicks = $ticks,
                    OffsetMinutes = $offset,
                    Units = $units,
                    DurationHours = $duration,
                    CarbsGrams = $carbs,
                    Purpose = $purpose,
                    GlucoseMmol = $glucose,
                    RecordType = $recordType,
                    DedupeKey = $key
                WHERE Id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", record.Id.ToString());
            cmd.Parameters.AddWithValue("$ticks", record.Timestamp.ToUniversalTime().UtcDateTime.Ticks);
            cmd.Parameters.AddWithValue("$offset", (int)record.Timestamp.Offset.TotalMinutes);
            cmd.Parameters.AddWithValue("$units", units);
            cmd.Parameters.AddWithValue("$duration", duration);
            cmd.Parameters.AddWithValue("$carbs", carbs);
            cmd.Parameters.AddWithValue("$purpose", record.Purpose ?? string.Empty);
            cmd.Parameters.AddWithValue("$glucose", record.GlucoseMmol);
            cmd.Parameters.AddWithValue("$recordType", rType);
            cmd.Parameters.AddWithValue("$key", key);
            bool updated = cmd.ExecuteNonQuery() > 0;
            if (updated)
            {
                if (!string.IsNullOrEmpty(oldDateKey))
                    RecomputeDailySummaryInternal(conn, oldDateKey);
                var newDateKey = record.Timestamp.ToString("yyyy-MM-dd");
                if (newDateKey != oldDateKey)
                    RecomputeDailySummaryInternal(conn, newDateKey);
            }
            return updated;
        }
    }

    public bool DeleteById(Guid id)
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            string? oldDateKey = GetDateKeyByIdInternal(conn, id);

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM Injections WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", id.ToString());
            bool deleted = cmd.ExecuteNonQuery() > 0;
            if (deleted && !string.IsNullOrEmpty(oldDateKey))
                RecomputeDailySummaryInternal(conn, oldDateKey);
            return deleted;
        }
    }

    public DailySummary GetOrComputeDailySummary(string dateKey)
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT DateKey, DataPointCount, InjectionCount, CheckpointCount, TotalInsulinUnits, UpdatedAtUtcTicks
                FROM DailySummaries
                WHERE DateKey = $dateKey;
                """;
            cmd.Parameters.AddWithValue("$dateKey", dateKey);
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                return new DailySummary(
                    reader.GetString(0),
                    reader.GetInt32(1),
                    reader.GetInt32(2),
                    reader.GetInt32(3),
                    Math.Round(reader.GetDouble(4), 2),
                    new DateTimeOffset(new DateTime(reader.GetInt64(5), DateTimeKind.Utc))
                );
            }
            return RecomputeDailySummaryInternal(conn, dateKey);
        }
    }

    public DailySummary RecomputeDailySummary(string dateKey)
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            return RecomputeDailySummaryInternal(conn, dateKey);
        }
    }

    private static string? GetDateKeyByIdInternal(SqliteConnection conn, Guid id)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT TimestampUtcTicks, OffsetMinutes FROM Injections WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            var utc = new DateTime(reader.GetInt64(0), DateTimeKind.Utc);
            var ts = new DateTimeOffset(utc).ToOffset(TimeSpan.FromMinutes(reader.GetInt32(1)));
            return ts.ToString("yyyy-MM-dd");
        }
        return null;
    }

    private static DailySummary RecomputeDailySummaryInternal(SqliteConnection conn, string dateKey)
    {
        if (!DateOnly.TryParseExact(dateKey, "yyyy-MM-dd", out var day))
            day = DateOnly.FromDateTime(DateTime.Now);

        var startApprox = day.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).Ticks;
        var endApprox = day.AddDays(2).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).Ticks;

        int dataPoints = 0, injections = 0, checkpoints = 0;
        double totalUnits = 0.0;

        using (var q = conn.CreateCommand())
        {
            q.CommandText = """
                SELECT TimestampUtcTicks, OffsetMinutes, Units, RecordType
                FROM Injections
                WHERE TimestampUtcTicks >= $start AND TimestampUtcTicks <= $end;
                """;
            q.Parameters.AddWithValue("$start", startApprox);
            q.Parameters.AddWithValue("$end", endApprox);
            using var r = q.ExecuteReader();
            while (r.Read())
            {
                var utc = new DateTime(r.GetInt64(0), DateTimeKind.Utc);
                var ts = new DateTimeOffset(utc).ToOffset(TimeSpan.FromMinutes(r.GetInt32(1)));
                if (ts.ToString("yyyy-MM-dd") != dateKey) continue;

                double units = r.GetDouble(2);
                string rType = r.IsDBNull(3) ? RecordTypes.InsulinInject : RecordTypes.Normalize(r.GetString(3));
                dataPoints++;
                if (rType == RecordTypes.Checkpoint) checkpoints++;
                else { injections++; totalUnits += units; }
            }
        }

        totalUnits = Math.Round(totalUnits, 2);
        var nowUtc = DateTimeOffset.UtcNow;

        using (var up = conn.CreateCommand())
        {
            up.CommandText = """
                INSERT OR REPLACE INTO DailySummaries
                    (DateKey, DataPointCount, InjectionCount, CheckpointCount, TotalInsulinUnits, UpdatedAtUtcTicks)
                VALUES
                    ($dateKey, $points, $inj, $cp, $units, $ticks);
                """;
            up.Parameters.AddWithValue("$dateKey", dateKey);
            up.Parameters.AddWithValue("$points", dataPoints);
            up.Parameters.AddWithValue("$inj", injections);
            up.Parameters.AddWithValue("$cp", checkpoints);
            up.Parameters.AddWithValue("$units", totalUnits);
            up.Parameters.AddWithValue("$ticks", nowUtc.UtcDateTime.Ticks);
            up.ExecuteNonQuery();
        }

        return new DailySummary(dateKey, dataPoints, injections, checkpoints, totalUnits, nowUtc);
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }
}
