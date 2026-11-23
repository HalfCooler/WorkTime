using System.Globalization;
using Microsoft.Data.Sqlite;
using WorkTime.Models;

namespace WorkTime.Data;

/// <summary>
/// 本地 SQLite 持久化层（支持 Windows 与 Android 离线读写，毫秒级响应）。
/// </summary>
public sealed class AttendanceDatabase
{
    private readonly string _connectionString;

    public string DatabasePath { get; }

    public AttendanceDatabase(string? databasePath = null)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var folder = Path.Combine(appData, "WorkTime");
            Directory.CreateDirectory(folder);
            databasePath = Path.Combine(folder, "worktime.db");
        }
        else if (databasePath != ":memory:")
        {
            var dir = Path.GetDirectoryName(databasePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }

        DatabasePath = databasePath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        InitializeSchema();
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    private void InitializeSchema()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;

            CREATE TABLE IF NOT EXISTS intern_profile (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                hire_date TEXT NOT NULL,
                leave_date TEXT NULL,
                monthly_allowance TEXT NOT NULL,
                housing_subsidy TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS daily_attendance (
                work_date TEXT PRIMARY KEY,
                first_punch_seconds INTEGER NULL,
                last_punch_seconds INTEGER NULL,
                is_full_day_leave INTEGER NOT NULL DEFAULT 0,
                anomaly_resolved INTEGER NOT NULL DEFAULT 0,
                note TEXT NOT NULL DEFAULT ''
            );

            CREATE TABLE IF NOT EXISTS leave_segment (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                work_date TEXT NOT NULL,
                start_seconds INTEGER NOT NULL,
                end_seconds INTEGER NOT NULL,
                note TEXT NOT NULL DEFAULT ''
            );

            CREATE INDEX IF NOT EXISTS idx_leave_segment_work_date ON leave_segment(work_date);

            CREATE TABLE IF NOT EXISTS holiday_override (
                date TEXT PRIMARY KEY,
                kind INTEGER NOT NULL,
                name TEXT NOT NULL DEFAULT '',
                is_user_override INTEGER NOT NULL DEFAULT 0
            );
            """;
        cmd.ExecuteNonQuery();

        // Schema v2 迁移：清理旧版本联网同步缓存（旧版未区分三倍工资法定节假日与调休双休日），保留所有用户手动覆写项
        using var versionCmd = conn.CreateCommand();
        versionCmd.CommandText = "PRAGMA user_version;";
        var userVersion = Convert.ToInt32(versionCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (userVersion < 2)
        {
            using var migrateCmd = conn.CreateCommand();
            migrateCmd.CommandText = """
                DELETE FROM holiday_override WHERE is_user_override = 0;
                PRAGMA user_version = 2;
                """;
            migrateCmd.ExecuteNonQuery();
        }
    }

    public InternProfile GetProfile()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT hire_date, leave_date, monthly_allowance, housing_subsidy FROM intern_profile WHERE id = 1;";
        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            return new InternProfile
            {
                Id = 1,
                HireDate = DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                LeaveDate = reader.IsDBNull(1)
                    ? null
                    : DateOnly.ParseExact(reader.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                MonthlyAllowance = decimal.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
                HousingSubsidy = decimal.Parse(reader.GetString(3), CultureInfo.InvariantCulture)
            };
        }

        var defaultProfile = new InternProfile
        {
            Id = 1,
            HireDate = DateOnly.FromDateTime(DateTime.Today),
            LeaveDate = null,
            MonthlyAllowance = 9000m,
            HousingSubsidy = 0m
        };
        SaveProfile(defaultProfile);
        return defaultProfile;
    }

    public void SaveProfile(InternProfile profile)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO intern_profile (id, hire_date, leave_date, monthly_allowance, housing_subsidy)
            VALUES (1, $hireDate, $leaveDate, $allowance, $subsidy)
            ON CONFLICT(id) DO UPDATE SET
                hire_date = excluded.hire_date,
                leave_date = excluded.leave_date,
                monthly_allowance = excluded.monthly_allowance,
                housing_subsidy = excluded.housing_subsidy;
            """;
        cmd.Parameters.AddWithValue("$hireDate", profile.HireDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$leaveDate",
            profile.LeaveDate.HasValue
                ? profile.LeaveDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : DBNull.Value);
        cmd.Parameters.AddWithValue("$allowance", profile.MonthlyAllowance.ToString(CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$subsidy", profile.HousingSubsidy.ToString(CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    public DailyAttendance? GetAttendance(DateOnly workDate)
    {
        var map = GetAttendanceRange(workDate, workDate);
        return map.TryGetValue(workDate, out var record) ? record : null;
    }

    public Dictionary<DateOnly, DailyAttendance> GetAttendanceRange(DateOnly startDate, DateOnly endDate)
    {
        var result = new Dictionary<DateOnly, DailyAttendance>();
        using var conn = OpenConnection();

        var startStr = startDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var endStr = endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT work_date, first_punch_seconds, last_punch_seconds, is_full_day_leave, anomaly_resolved, note
                FROM daily_attendance
                WHERE work_date >= $start AND work_date <= $end
                ORDER BY work_date;
                """;
            cmd.Parameters.AddWithValue("$start", startStr);
            cmd.Parameters.AddWithValue("$end", endStr);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var date = DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                result[date] = new DailyAttendance
                {
                    WorkDate = date,
                    FirstPunch = reader.IsDBNull(1) ? null : TimeSpan.FromSeconds(reader.GetInt64(1)),
                    LastPunch = reader.IsDBNull(2) ? null : TimeSpan.FromSeconds(reader.GetInt64(2)),
                    IsFullDayLeave = reader.GetInt32(3) != 0,
                    AnomalyResolved = reader.GetInt32(4) != 0,
                    Note = reader.GetString(5)
                };
            }
        }

        using (var segCmd = conn.CreateCommand())
        {
            segCmd.CommandText = """
                SELECT id, work_date, start_seconds, end_seconds, note
                FROM leave_segment
                WHERE work_date >= $start AND work_date <= $end
                ORDER BY work_date, start_seconds;
                """;
            segCmd.Parameters.AddWithValue("$start", startStr);
            segCmd.Parameters.AddWithValue("$end", endStr);

            using var reader = segCmd.ExecuteReader();
            while (reader.Read())
            {
                var date = DateOnly.ParseExact(reader.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!result.TryGetValue(date, out var attendance))
                {
                    attendance = new DailyAttendance { WorkDate = date };
                    result[date] = attendance;
                }

                attendance.LeaveSegments.Add(new LeaveSegment
                {
                    Id = reader.GetInt64(0),
                    WorkDate = date,
                    StartOffset = TimeSpan.FromSeconds(reader.GetInt64(2)),
                    EndOffset = TimeSpan.FromSeconds(reader.GetInt64(3)),
                    Note = reader.GetString(4)
                });
            }
        }

        return result;
    }

    public List<DailyAttendance> GetAllAttendance()
        => GetAttendanceRange(new DateOnly(2000, 1, 1), new DateOnly(2099, 12, 31))
            .Values
            .OrderBy(r => r.WorkDate)
            .ToList();

    public void SaveAttendance(DailyAttendance record)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        SaveAttendanceInternal(conn, tx, record);
        tx.Commit();
    }

    public void DeleteAttendance(DateOnly workDate)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        var dateStr = workDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM leave_segment WHERE work_date = $date;";
            cmd.Parameters.AddWithValue("$date", dateStr);
            cmd.ExecuteNonQuery();
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM daily_attendance WHERE work_date = $date;";
            cmd.Parameters.AddWithValue("$date", dateStr);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    public List<HolidayEntry> GetAllHolidayEntries()
    {
        var list = new List<HolidayEntry>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT date, kind, name, is_user_override FROM holiday_override ORDER BY date;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new HolidayEntry
            {
                Date = DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                Kind = (DayKind)reader.GetInt32(1),
                Name = reader.GetString(2),
                IsUserOverride = reader.GetInt32(3) != 0
            });
        }

        return list;
    }

    public void UpsertHolidayEntry(HolidayEntry entry)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO holiday_override (date, kind, name, is_user_override)
            VALUES ($date, $kind, $name, $isUser)
            ON CONFLICT(date) DO UPDATE SET
                kind = excluded.kind,
                name = excluded.name,
                is_user_override = excluded.is_user_override;
            """;
        cmd.Parameters.AddWithValue("$date", entry.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$kind", (int)entry.Kind);
        cmd.Parameters.AddWithValue("$name", entry.Name);
        cmd.Parameters.AddWithValue("$isUser", entry.IsUserOverride ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public void UpsertSyncedHolidays(IEnumerable<HolidayEntry> entries)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        foreach (var entry in entries)
        {
            // 不覆盖用户手动覆写的日期
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO holiday_override (date, kind, name, is_user_override)
                VALUES ($date, $kind, $name, 0)
                ON CONFLICT(date) DO UPDATE SET
                    kind = excluded.kind,
                    name = excluded.name
                WHERE holiday_override.is_user_override = 0;
                """;
            cmd.Parameters.AddWithValue("$date", entry.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$kind", (int)entry.Kind);
            cmd.Parameters.AddWithValue("$name", entry.Name);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    public void DeleteHolidayOverride(DateOnly date)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM holiday_override WHERE date = $date AND is_user_override = 1;";
        cmd.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 事务性全量替换数据（用于 JSON 导入恢复）。
    /// </summary>
    public void ReplaceAllData(
        InternProfile profile,
        IEnumerable<DailyAttendance> records,
        IEnumerable<HolidayEntry> holidayEntries)
    {
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        using (var clear = conn.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = """
                DELETE FROM leave_segment;
                DELETE FROM daily_attendance;
                DELETE FROM holiday_override;
                """;
            clear.ExecuteNonQuery();
        }

        using (var profCmd = conn.CreateCommand())
        {
            profCmd.Transaction = tx;
            profCmd.CommandText = """
                INSERT INTO intern_profile (id, hire_date, leave_date, monthly_allowance, housing_subsidy)
                VALUES (1, $hireDate, $leaveDate, $allowance, $subsidy)
                ON CONFLICT(id) DO UPDATE SET
                    hire_date = excluded.hire_date,
                    leave_date = excluded.leave_date,
                    monthly_allowance = excluded.monthly_allowance,
                    housing_subsidy = excluded.housing_subsidy;
                """;
            profCmd.Parameters.AddWithValue("$hireDate", profile.HireDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            profCmd.Parameters.AddWithValue("$leaveDate",
                profile.LeaveDate.HasValue
                    ? profile.LeaveDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : DBNull.Value);
            profCmd.Parameters.AddWithValue("$allowance", profile.MonthlyAllowance.ToString(CultureInfo.InvariantCulture));
            profCmd.Parameters.AddWithValue("$subsidy", profile.HousingSubsidy.ToString(CultureInfo.InvariantCulture));
            profCmd.ExecuteNonQuery();
        }

        foreach (var record in records)
        {
            SaveAttendanceInternal(conn, tx, record);
        }

        foreach (var entry in holidayEntries)
        {
            using var hCmd = conn.CreateCommand();
            hCmd.Transaction = tx;
            hCmd.CommandText = """
                INSERT INTO holiday_override (date, kind, name, is_user_override)
                VALUES ($date, $kind, $name, $isUser)
                ON CONFLICT(date) DO UPDATE SET
                    kind = excluded.kind,
                    name = excluded.name,
                    is_user_override = excluded.is_user_override;
                """;
            hCmd.Parameters.AddWithValue("$date", entry.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            hCmd.Parameters.AddWithValue("$kind", (int)entry.Kind);
            hCmd.Parameters.AddWithValue("$name", entry.Name);
            hCmd.Parameters.AddWithValue("$isUser", entry.IsUserOverride ? 1 : 0);
            hCmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static void SaveAttendanceInternal(SqliteConnection conn, SqliteTransaction tx, DailyAttendance record)
    {
        var dateStr = record.WorkDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO daily_attendance (work_date, first_punch_seconds, last_punch_seconds, is_full_day_leave, anomaly_resolved, note)
                VALUES ($date, $first, $last, $fullLeave, $resolved, $note)
                ON CONFLICT(work_date) DO UPDATE SET
                    first_punch_seconds = excluded.first_punch_seconds,
                    last_punch_seconds = excluded.last_punch_seconds,
                    is_full_day_leave = excluded.is_full_day_leave,
                    anomaly_resolved = excluded.anomaly_resolved,
                    note = excluded.note;
                """;
            cmd.Parameters.AddWithValue("$date", dateStr);
            cmd.Parameters.AddWithValue("$first",
                record.FirstPunch.HasValue ? (long)Math.Floor(record.FirstPunch.Value.TotalSeconds) : DBNull.Value);
            cmd.Parameters.AddWithValue("$last",
                record.LastPunch.HasValue ? (long)Math.Floor(record.LastPunch.Value.TotalSeconds) : DBNull.Value);
            cmd.Parameters.AddWithValue("$fullLeave", record.IsFullDayLeave ? 1 : 0);
            cmd.Parameters.AddWithValue("$resolved", record.AnomalyResolved ? 1 : 0);
            cmd.Parameters.AddWithValue("$note", record.Note ?? string.Empty);
            cmd.ExecuteNonQuery();
        }

        using (var delSeg = conn.CreateCommand())
        {
            delSeg.Transaction = tx;
            delSeg.CommandText = "DELETE FROM leave_segment WHERE work_date = $date;";
            delSeg.Parameters.AddWithValue("$date", dateStr);
            delSeg.ExecuteNonQuery();
        }

        foreach (var seg in record.LeaveSegments)
        {
            using var insSeg = conn.CreateCommand();
            insSeg.Transaction = tx;
            insSeg.CommandText = """
                INSERT INTO leave_segment (work_date, start_seconds, end_seconds, note)
                VALUES ($date, $start, $end, $note);
                """;
            insSeg.Parameters.AddWithValue("$date", dateStr);
            insSeg.Parameters.AddWithValue("$start", (long)Math.Floor(seg.StartOffset.TotalSeconds));
            insSeg.Parameters.AddWithValue("$end", (long)Math.Floor(seg.EndOffset.TotalSeconds));
            insSeg.Parameters.AddWithValue("$note", seg.Note ?? string.Empty);
            insSeg.ExecuteNonQuery();
        }
    }
}
