using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace InsulinBridge.Core;

public sealed class SqliteLogStore : IInjectionStore
{
    private static bool _providerInit;
    private static readonly object _providerLock = new();
    private static readonly ConcurrentDictionary<string , SemaphoreSlim> _gates = new();
    private readonly string _connStr;
    private bool _initialized;

    public SqliteLogStore(string dbPath)
    {
        var full = Path.GetFullPath(dbPath);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        _connStr = new SqliteConnectionStringBuilder { DataSource = full , Mode = SqliteOpenMode.ReadWriteCreate , Cache = SqliteCacheMode.Shared }.ToString();
    }

    private static void EnsureProvider()
    {
        if (_providerInit)
            return;
        lock (_providerLock)
        {
            if (!_providerInit)
            {
                try
                {
                    SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
                    SQLitePCL.raw.FreezeProvider();
                }
                catch (InvalidOperationException)
                {
                    // Provider is already frozen/initialized
                }
                _providerInit = true;
            }
        }
    }

    private SemaphoreSlim Gate(string pid) => _gates.GetOrAdd(pid , _ => new SemaphoreSlim(1 , 1));
    private SqliteConnection Open() { EnsureProvider(); var c = new SqliteConnection(_connStr); c.Open(); return c; }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_initialized)
            return;
        using var conn = Open();
        using (var p = conn.CreateCommand())
        { p.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;"; await p.ExecuteNonQueryAsync(ct); }
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "CREATE TABLE IF NOT EXISTS Injections (Id INTEGER PRIMARY KEY AUTOINCREMENT, PatientId TEXT NOT NULL, RecordType TEXT NOT NULL, TimestampUtc TEXT NOT NULL, Units REAL NOT NULL, CarbsGrams REAL NOT NULL, DurationHours REAL NOT NULL, GlucoseMmol REAL NOT NULL, Purpose TEXT NOT NULL, DedupeKey TEXT NOT NULL UNIQUE); CREATE INDEX IF NOT EXISTS IX_Injections_Patient_Time ON Injections (PatientId, TimestampUtc DESC); CREATE TABLE IF NOT EXISTS DailySummaries (PatientId TEXT NOT NULL, DateKey TEXT NOT NULL, DataPointCount INTEGER NOT NULL, CheckpointCount INTEGER NOT NULL, InjectionCount INTEGER NOT NULL, TotalInsulinUnits REAL NOT NULL, UpdatedAtUtcTicks INTEGER NOT NULL, PRIMARY KEY (PatientId, DateKey)); CREATE TABLE IF NOT EXISTS CalcConfigs (PatientId TEXT PRIMARY KEY, BasalRatePerHour REAL NOT NULL, IcrGramsPerUnit REAL NOT NULL, CorrectionFactorMmolPerUnit REAL NOT NULL, TargetGlucoseMmol REAL NOT NULL, MaxSingleDoseUnits REAL NOT NULL, ActionDurationHours REAL NOT NULL, PeakHours REAL NOT NULL, MinIntervalHours REAL NOT NULL, TimeZoneId TEXT NOT NULL);";
            await c.ExecuteNonQueryAsync(ct);
        }
        _initialized = true;
    }

    public async Task<AppendResult> AppendDeduplicatedAsync(InjectionCreateCommand cmd , CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        var norm = InsulinCalculator.NormalizeAndValidate(cmd);
        var key = InsulinCalculator.BuildDedupeKey(norm.PatientId , norm.RecordType , norm.TimestampUtc , norm.Units , norm.GlucoseMmol);
        var gate = Gate(norm.PatientId);
        await gate.WaitAsync(ct);
        try
        {
            var cfg = await GetConfigInternalAsync(norm.PatientId , ct);
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            using (var chk = conn.CreateCommand())
            { chk.Transaction = tx; chk.CommandText = "SELECT Id FROM Injections WHERE DedupeKey=$k LIMIT 1;"; chk.Parameters.AddWithValue("$k" , key); if (await chk.ExecuteScalarAsync(ct) is not null) { tx.Commit(); return new AppendResult("DuplicateSkipped" , null); } }
            long id;
            using (var ins = conn.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText = "INSERT INTO Injections (PatientId,RecordType,TimestampUtc,Units,CarbsGrams,DurationHours,GlucoseMmol,Purpose,DedupeKey) VALUES ($p,$t,$ts,$u,$c,$d,$g,$pur,$k); SELECT last_insert_rowid();";
                ins.Parameters.AddWithValue("$p" , norm.PatientId);
                ins.Parameters.AddWithValue("$t" , norm.RecordType);
                ins.Parameters.AddWithValue("$ts" , norm.TimestampUtc.UtcDateTime.ToString("O"));
                ins.Parameters.AddWithValue("$u" , norm.Units);
                ins.Parameters.AddWithValue("$c" , norm.CarbsGrams);
                ins.Parameters.AddWithValue("$d" , norm.DurationHours);
                ins.Parameters.AddWithValue("$g" , norm.GlucoseMmol);
                ins.Parameters.AddWithValue("$pur" , norm.Purpose);
                ins.Parameters.AddWithValue("$k" , key);
                id = Convert.ToInt64(await ins.ExecuteScalarAsync(ct));
            }
            await RecomputeDailySummaryTxAsync(conn , tx , norm.PatientId , ToLocalDateKey(norm.TimestampUtc , cfg.TimeZoneId) , cfg.TimeZoneId , ct);
            tx.Commit();
            return new AppendResult("Inserted" , new InjectionRecord(id , norm.PatientId , norm.RecordType , norm.TimestampUtc.ToUniversalTime() , norm.Units , norm.CarbsGrams , norm.DurationHours , norm.GlucoseMmol , norm.Purpose , key));
        }
        finally { gate.Release(); }
    }

    public async Task<bool> UpdateAsync(long id , string patientId , InjectionCreateCommand cmd , CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        var norm = InsulinCalculator.NormalizeAndValidate(cmd with { PatientId = patientId });
        var key = InsulinCalculator.BuildDedupeKey(patientId , norm.RecordType , norm.TimestampUtc , norm.Units , norm.GlucoseMmol);
        var gate = Gate(patientId);
        await gate.WaitAsync(ct);
        try
        {
            var cfg = await GetConfigInternalAsync(patientId , ct);
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            DateTimeOffset? oldTs = null;
            using (var sel = conn.CreateCommand())
            { sel.Transaction = tx; sel.CommandText = "SELECT TimestampUtc FROM Injections WHERE Id=$id AND PatientId=$p;"; sel.Parameters.AddWithValue("$id" , id); sel.Parameters.AddWithValue("$p" , patientId); var v = await sel.ExecuteScalarAsync(ct); if (v is null) return false; oldTs = DateTimeOffset.Parse(v.ToString()! , CultureInfo.InvariantCulture , DateTimeStyles.RoundtripKind); }
            using (var upd = conn.CreateCommand())
            { upd.Transaction = tx; upd.CommandText = "UPDATE Injections SET RecordType=$t,TimestampUtc=$ts,Units=$u,CarbsGrams=$c,DurationHours=$d,GlucoseMmol=$g,Purpose=$pur,DedupeKey=$k WHERE Id=$id AND PatientId=$p;"; upd.Parameters.AddWithValue("$id" , id); upd.Parameters.AddWithValue("$p" , patientId); upd.Parameters.AddWithValue("$t" , norm.RecordType); upd.Parameters.AddWithValue("$ts" , norm.TimestampUtc.UtcDateTime.ToString("O")); upd.Parameters.AddWithValue("$u" , norm.Units); upd.Parameters.AddWithValue("$c" , norm.CarbsGrams); upd.Parameters.AddWithValue("$d" , norm.DurationHours); upd.Parameters.AddWithValue("$g" , norm.GlucoseMmol); upd.Parameters.AddWithValue("$pur" , norm.Purpose); upd.Parameters.AddWithValue("$k" , key); await upd.ExecuteNonQueryAsync(ct); }
            var dates = new HashSet<string> { ToLocalDateKey(norm.TimestampUtc , cfg.TimeZoneId) };
            if (oldTs.HasValue)
                dates.Add(ToLocalDateKey(oldTs.Value , cfg.TimeZoneId));
            foreach (var dk in dates)
                await RecomputeDailySummaryTxAsync(conn , tx , patientId , dk , cfg.TimeZoneId , ct);
            tx.Commit();
            return true;
        }
        finally { gate.Release(); }
    }

    public async Task<bool> DeleteAsync(long id , string patientId , CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        var gate = Gate(patientId);
        await gate.WaitAsync(ct);
        try
        {
            var cfg = await GetConfigInternalAsync(patientId , ct);
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            DateTimeOffset? oldTs = null;
            using (var sel = conn.CreateCommand())
            { sel.Transaction = tx; sel.CommandText = "SELECT TimestampUtc FROM Injections WHERE Id=$id AND PatientId=$p;"; sel.Parameters.AddWithValue("$id" , id); sel.Parameters.AddWithValue("$p" , patientId); var v = await sel.ExecuteScalarAsync(ct); if (v is null) return false; oldTs = DateTimeOffset.Parse(v.ToString()! , CultureInfo.InvariantCulture , DateTimeStyles.RoundtripKind); }
            using (var del = conn.CreateCommand())
            { del.Transaction = tx; del.CommandText = "DELETE FROM Injections WHERE Id=$id AND PatientId=$p;"; del.Parameters.AddWithValue("$id" , id); del.Parameters.AddWithValue("$p" , patientId); await del.ExecuteNonQueryAsync(ct); }
            if (oldTs.HasValue)
                await RecomputeDailySummaryTxAsync(conn , tx , patientId , ToLocalDateKey(oldTs.Value , cfg.TimeZoneId) , cfg.TimeZoneId , ct);
            tx.Commit();
            return true;
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<InjectionRecord>> QueryRangeAsync(string patientId , DateTimeOffset? fromUtc = null , DateTimeOffset? toUtc = null , string? recordType = null , bool dedupe = false , int? limit = null , CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        var clauses = new List<string> { "PatientId=$p" };
        cmd.Parameters.AddWithValue("$p" , patientId);
        if (fromUtc.HasValue)
        { clauses.Add("TimestampUtc>=$f"); cmd.Parameters.AddWithValue("$f" , fromUtc.Value.UtcDateTime.ToString("O")); }
        if (toUtc.HasValue)
        { clauses.Add("TimestampUtc<=$t"); cmd.Parameters.AddWithValue("$t" , toUtc.Value.UtcDateTime.ToString("O")); }
        if (!string.IsNullOrWhiteSpace(recordType) && recordType != "all")
        { clauses.Add("RecordType=$rt"); cmd.Parameters.AddWithValue("$rt" , recordType); }
        string lim = limit.HasValue && limit.Value > 0 ? $" LIMIT {limit.Value}" : "";
        cmd.CommandText = $"SELECT Id,PatientId,RecordType,TimestampUtc,Units,CarbsGrams,DurationHours,GlucoseMmol,Purpose,DedupeKey FROM Injections WHERE {string.Join(" AND " , clauses)} ORDER BY TimestampUtc DESC{lim};";
        var list = new List<InjectionRecord>();
        using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new InjectionRecord(r.GetInt64(0) , r.GetString(1) , r.GetString(2) , DateTimeOffset.Parse(r.GetString(3) , CultureInfo.InvariantCulture , DateTimeStyles.RoundtripKind) , r.GetDouble(4) , r.GetDouble(5) , r.GetDouble(6) , r.GetDouble(7) , r.GetString(8) , r.GetString(9)));
        return dedupe ? list.DistinctBy(x => x.DedupeKey).ToList() : list;
    }

    public async Task<ImportResult> ImportRecordsAsync(string patientId , IEnumerable<(int Line , InjectionCreateCommand Cmd)> rows , CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        int total = 0, inserted = 0, dupes = 0;
        var errors = new List<ImportError>();
        var staged = new List<(InjectionCreateCommand Cmd , string Key)>();
        foreach (var (line , raw) in rows)
        { total++; try { var n = InsulinCalculator.NormalizeAndValidate(raw with { PatientId = patientId }); staged.Add((n , InsulinCalculator.BuildDedupeKey(patientId , n.RecordType , n.TimestampUtc , n.Units , n.GlucoseMmol))); } catch (Exception ex) { errors.Add(new ImportError(line , ex.Message)); } }
        var dates = new HashSet<string>();
        var gate = Gate(patientId);
        await gate.WaitAsync(ct);
        try
        {
            var cfg = await GetConfigInternalAsync(patientId , ct);
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            foreach (var (n , k) in staged)
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = "INSERT OR IGNORE INTO Injections (PatientId,RecordType,TimestampUtc,Units,CarbsGrams,DurationHours,GlucoseMmol,Purpose,DedupeKey) VALUES ($p,$t,$ts,$u,$c,$d,$g,$pur,$k);";
                ins.Parameters.AddWithValue("$p" , patientId);
                ins.Parameters.AddWithValue("$t" , n.RecordType);
                ins.Parameters.AddWithValue("$ts" , n.TimestampUtc.UtcDateTime.ToString("O"));
                ins.Parameters.AddWithValue("$u" , n.Units);
                ins.Parameters.AddWithValue("$c" , n.CarbsGrams);
                ins.Parameters.AddWithValue("$d" , n.DurationHours);
                ins.Parameters.AddWithValue("$g" , n.GlucoseMmol);
                ins.Parameters.AddWithValue("$pur" , n.Purpose);
                ins.Parameters.AddWithValue("$k" , k);
                if (await ins.ExecuteNonQueryAsync(ct) == 0)
                    dupes++;
                else
                { inserted++; dates.Add(ToLocalDateKey(n.TimestampUtc , cfg.TimeZoneId)); }
            }
            foreach (var dk in dates)
                await RecomputeDailySummaryTxAsync(conn , tx , patientId , dk , cfg.TimeZoneId , ct);
            tx.Commit();
        }
        finally { gate.Release(); }
        return new ImportResult(total , inserted , dupes , errors , dates.OrderBy(x => x).ToList());
    }

    public async Task<DailySummary> GetOrComputeDailySummaryAsync(string patientId , string dateKey , CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        var cfg = await GetConfigInternalAsync(patientId , ct);
        using var conn = Open();
        using (var cmd = conn.CreateCommand())
        { cmd.CommandText = "SELECT PatientId,DateKey,DataPointCount,CheckpointCount,InjectionCount,TotalInsulinUnits,UpdatedAtUtcTicks FROM DailySummaries WHERE PatientId=$p AND DateKey=$dk LIMIT 1;"; cmd.Parameters.AddWithValue("$p" , patientId); cmd.Parameters.AddWithValue("$dk" , dateKey); using var r = await cmd.ExecuteReaderAsync(ct); if (await r.ReadAsync(ct)) return new DailySummary(r.GetString(0) , r.GetString(1) , r.GetInt32(2) , r.GetInt32(3) , r.GetInt32(4) , r.GetDouble(5) , r.GetInt64(6)); }
        var gate = Gate(patientId);
        await gate.WaitAsync(ct);
        try
        { using var tx = conn.BeginTransaction(); await RecomputeDailySummaryTxAsync(conn , tx , patientId , dateKey , cfg.TimeZoneId , ct); tx.Commit(); }
        finally { gate.Release(); }
        return await GetOrComputeDailySummaryAsync(patientId , dateKey , ct);
    }

    public async Task<CalculationConfig> GetConfigAsync(string patientId , CancellationToken ct = default) { await InitializeAsync(ct); return await GetConfigInternalAsync(patientId , ct); }

    public async Task SaveConfigAsync(CalculationConfig config , CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        var gate = Gate(config.PatientId);
        await gate.WaitAsync(ct);
        try
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO CalcConfigs VALUES ($p,$b,$i,$f,$t,$m,$d,$pk,$mi,$tz) ON CONFLICT(PatientId) DO UPDATE SET BasalRatePerHour=excluded.BasalRatePerHour,IcrGramsPerUnit=excluded.IcrGramsPerUnit,CorrectionFactorMmolPerUnit=excluded.CorrectionFactorMmolPerUnit,TargetGlucoseMmol=excluded.TargetGlucoseMmol,MaxSingleDoseUnits=excluded.MaxSingleDoseUnits,ActionDurationHours=excluded.ActionDurationHours,PeakHours=excluded.PeakHours,MinIntervalHours=excluded.MinIntervalHours,TimeZoneId=excluded.TimeZoneId;";
            cmd.Parameters.AddWithValue("$p" , config.PatientId);
            cmd.Parameters.AddWithValue("$b" , config.BasalRatePerHour);
            cmd.Parameters.AddWithValue("$i" , config.IcrGramsPerUnit);
            cmd.Parameters.AddWithValue("$f" , config.CorrectionFactorMmolPerUnit);
            cmd.Parameters.AddWithValue("$t" , config.TargetGlucoseMmol);
            cmd.Parameters.AddWithValue("$m" , config.MaxSingleDoseUnits);
            cmd.Parameters.AddWithValue("$d" , config.ActionDurationHours);
            cmd.Parameters.AddWithValue("$pk" , config.PeakHours);
            cmd.Parameters.AddWithValue("$mi" , config.MinIntervalHours);
            cmd.Parameters.AddWithValue("$tz" , config.TimeZoneId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { gate.Release(); }
    }

    private async Task<CalculationConfig> GetConfigInternalAsync(string patientId , CancellationToken ct)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT BasalRatePerHour,IcrGramsPerUnit,CorrectionFactorMmolPerUnit,TargetGlucoseMmol,MaxSingleDoseUnits,ActionDurationHours,PeakHours,MinIntervalHours,TimeZoneId FROM CalcConfigs WHERE PatientId=$p LIMIT 1;";
        cmd.Parameters.AddWithValue("$p" , patientId);
        using var r = await cmd.ExecuteReaderAsync(ct);
        if (await r.ReadAsync(ct))
            return new CalculationConfig(patientId , r.GetDouble(0) , r.GetDouble(1) , r.GetDouble(2) , r.GetDouble(3) , r.GetDouble(4) , r.GetDouble(5) , r.GetDouble(6) , r.GetDouble(7) , r.GetString(8));
        return new CalculationConfig(patientId);
    }

    private static async Task RecomputeDailySummaryTxAsync(SqliteConnection conn , SqliteTransaction tx , string patientId , string dateKey , string tzId , CancellationToken ct)
    {
        var tz = ResolveTz(tzId);
        var day = DateOnly.ParseExact(dateKey , "yyyy-MM-dd" , CultureInfo.InvariantCulture);
        var sLoc = day.ToDateTime(TimeOnly.MinValue);
        var eLoc = day.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var sUtc = new DateTimeOffset(sLoc , tz.GetUtcOffset(sLoc)).ToUniversalTime();
        var eUtc = new DateTimeOffset(eLoc , tz.GetUtcOffset(eLoc)).ToUniversalTime();

        int pts = 0, cp = 0, inj = 0;
        double units = 0;

        using (var sel = conn.CreateCommand())
        {
            sel.Transaction = tx;
            sel.CommandText = "SELECT RecordType, Units FROM Injections WHERE PatientId = $p AND TimestampUtc >= $s AND TimestampUtc < $e;";
            sel.Parameters.AddWithValue("$p" , patientId);
            sel.Parameters.AddWithValue("$s" , sUtc.UtcDateTime.ToString("O"));
            sel.Parameters.AddWithValue("$e" , eUtc.UtcDateTime.ToString("O"));

            using var r = await sel.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                pts++;
                var rt = r.GetString(0);
                var u = r.GetDouble(1);
                if (rt == RecordTypes.Checkpoint)
                    cp++;
                else if (rt == RecordTypes.InsulinInject && u > 0)
                {
                    inj++;
                    units += u;
                }
            }
        }

        var roundedUnits = Math.Round(units , 2);
        var nowTicks = DateTimeOffset.UtcNow.UtcTicks;

        // 1. 先尝试 UPDATE
        int affected;
        using (var upd = conn.CreateCommand())
        {
            upd.Transaction = tx;
            upd.CommandText = @"
                UPDATE DailySummaries
                SET DataPointCount = $pts,
                    CheckpointCount = $cp,
                    InjectionCount = $inj,
                    TotalInsulinUnits = $u,
                    UpdatedAtUtcTicks = $ticks
                WHERE PatientId = $p AND DateKey = $dk;";
            upd.Parameters.AddWithValue("$p" , patientId);
            upd.Parameters.AddWithValue("$dk" , dateKey);
            upd.Parameters.AddWithValue("$pts" , pts);
            upd.Parameters.AddWithValue("$cp" , cp);
            upd.Parameters.AddWithValue("$inj" , inj);
            upd.Parameters.AddWithValue("$u" , roundedUnits);
            upd.Parameters.AddWithValue("$ticks" , nowTicks);

            affected = await upd.ExecuteNonQueryAsync(ct);
        }

        // 2. 若记录不存在，则执行 INSERT
        if (affected == 0)
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = @"
                INSERT INTO DailySummaries (PatientId, DateKey, DataPointCount, CheckpointCount, InjectionCount, TotalInsulinUnits, UpdatedAtUtcTicks)
                VALUES ($p, $dk, $pts, $cp, $inj, $u, $ticks);";
            ins.Parameters.AddWithValue("$p" , patientId);
            ins.Parameters.AddWithValue("$dk" , dateKey);
            ins.Parameters.AddWithValue("$pts" , pts);
            ins.Parameters.AddWithValue("$cp" , cp);
            ins.Parameters.AddWithValue("$inj" , inj);
            ins.Parameters.AddWithValue("$u" , roundedUnits);
            ins.Parameters.AddWithValue("$ticks" , nowTicks);

            await ins.ExecuteNonQueryAsync(ct);
        }
    }

    private static string ToLocalDateKey(DateTimeOffset utc , string tzId) => TimeZoneInfo.ConvertTime(utc , ResolveTz(tzId)).ToString("yyyy-MM-dd" , CultureInfo.InvariantCulture);
    private static TimeZoneInfo ResolveTz(string tzId) { try { return TimeZoneInfo.FindSystemTimeZoneById(tzId); } catch { return TimeZoneInfo.Utc; } }
}
