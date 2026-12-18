using WorkTime.Data;
using WorkTime.Models;
using WorkTime.Services;
using Xunit;

namespace WorkTime.Tests;

public class PersistenceTests
{
    [Fact]
    public void SqliteAndJsonBackup_RoundTrip_PreservesAllData()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "WorkTimeTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var dbPath1 = Path.Combine(tempDir, "db1.sqlite");
            var dbPath2 = Path.Combine(tempDir, "db2.sqlite");

            var db1 = new AttendanceDatabase(dbPath1);
            db1.SaveProfile(new InternProfile
            {
                HireDate = new DateOnly(2026, 10, 15),
                PayStartDate = new DateOnly(2026, 10, 16),
                LeaveDate = new DateOnly(2027, 1, 15),
                MonthlyAllowance = 9000m,
                HousingSubsidy = 1200m,
                RuleConfig = new AttendanceRuleConfig
                {
                    DayStartOffset = TimeSpan.FromHours(6),
                    FlexibleStart = new TimeSpan(8, 30, 0),
                    CoreStart = new TimeSpan(9, 30, 0),
                    CoreEnd = new TimeSpan(18, 0, 0),
                    LateGraceDuration = new TimeSpan(0, 5, 59),
                    RestIntervals = [new TimeInterval(TimeSpan.FromHours(12), new TimeSpan(13, 30, 0))]
                }
            });

            var record = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 10, 21),
                FirstPunch = new TimeSpan(8, 12, 34),
                LastPunch = new TimeSpan(25, 5, 10), // 次日 01:05:10
                IsFullDayLeave = false,
                AnomalyResolved = true,
                Note = "发版加班",
                LeaveSegments =
                [
                    new LeaveSegment
                    {
                        WorkDate = new DateOnly(2026, 10, 21),
                        StartOffset = TimeSpan.FromHours(10),
                        EndOffset = TimeSpan.FromHours(11),
                        Kind = LeaveSegmentKind.Leave,
                        Note = "短假"
                    },
                    new LeaveSegment
                    {
                        WorkDate = new DateOnly(2026, 10, 21),
                        StartOffset = TimeSpan.FromHours(14),
                        EndOffset = TimeSpan.FromHours(16),
                        Kind = LeaveSegmentKind.BusinessTrip,
                        Note = "外出公干"
                    }
                ]
            };
            db1.SaveAttendance(record);

            db1.UpsertHolidayEntry(new HolidayEntry
            {
                Date = new DateOnly(2026, 12, 25),
                Kind = DayKind.StatutoryHoliday,
                Name = "手动假期",
                IsUserOverride = true
            });

            var json = DataExportService.ExportToJson(db1);

            var db2 = new AttendanceDatabase(dbPath2);
            DataExportService.ImportFromJson(db2, json);

            var loadedProfile = db2.GetProfile();
            Assert.Equal(new DateOnly(2026, 10, 15), loadedProfile.HireDate);
            Assert.Equal(new DateOnly(2026, 10, 16), loadedProfile.PayStartDate);
            Assert.Equal(new DateOnly(2027, 1, 15), loadedProfile.LeaveDate);
            Assert.Equal(9000m, loadedProfile.MonthlyAllowance);
            Assert.Equal(1200m, loadedProfile.HousingSubsidy);
            Assert.Equal(TimeSpan.FromHours(6), loadedProfile.RuleConfig.DayStartOffset);
            Assert.Equal(new TimeSpan(8, 30, 0), loadedProfile.RuleConfig.FlexibleStart);
            Assert.Equal(new TimeSpan(9, 30, 0), loadedProfile.RuleConfig.CoreStart);
            Assert.Equal(new TimeSpan(18, 0, 0), loadedProfile.RuleConfig.CoreEnd);
            Assert.Equal(new TimeSpan(0, 5, 59), loadedProfile.RuleConfig.LateGraceDuration);
            Assert.Single(loadedProfile.RuleConfig.RestIntervals);

            var loadedRecord = db2.GetAttendance(new DateOnly(2026, 10, 21));
            Assert.NotNull(loadedRecord);
            Assert.Equal(new TimeSpan(8, 12, 34), loadedRecord.FirstPunch);
            Assert.Equal(new TimeSpan(25, 5, 10), loadedRecord.LastPunch);
            Assert.True(loadedRecord.AnomalyResolved);
            Assert.Equal("发版加班", loadedRecord.Note);
            Assert.Equal(2, loadedRecord.LeaveSegments.Count);
            Assert.Equal(TimeSpan.FromHours(10), loadedRecord.LeaveSegments[0].StartOffset);
            Assert.Equal(TimeSpan.FromHours(11), loadedRecord.LeaveSegments[0].EndOffset);
            Assert.Equal(LeaveSegmentKind.Leave, loadedRecord.LeaveSegments[0].Kind);
            Assert.Equal(LeaveSegmentKind.BusinessTrip, loadedRecord.LeaveSegments[1].Kind);

            var holidays = db2.GetAllHolidayEntries();
            Assert.Single(holidays);
            Assert.True(holidays[0].IsUserOverride);
            Assert.Equal("手动假期", holidays[0].Name);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void HolidayParsers_DistinguishStatutoryHolidaysFromAdjustedWeekends_AndRespectUserOverride()
    {
        const string holidayCnJson = """
            {
              "year": 2026,
              "days": [
                { "name": "国庆节", "date": "2026-10-01", "isOffDay": true },
                { "name": "国庆节", "date": "2026-10-04", "isOffDay": true },
                { "name": "国庆节", "date": "2026-10-05", "isOffDay": true },
                { "name": "国庆节", "date": "2026-10-10", "isOffDay": false }
              ]
            }
            """;

        var cnParsed = HolidayCalendarService.ParseHolidayCnJson(holidayCnJson);
        Assert.Equal(4, cnParsed.Count);
        Assert.Equal(DayKind.StatutoryHoliday, cnParsed[0].Kind); // 10/1 法定节假日
        Assert.Equal(DayKind.Weekend, cnParsed[1].Kind);          // 10/4 双休日
        Assert.Equal(DayKind.Weekend, cnParsed[2].Kind);          // 10/5 调休休息日
        Assert.Equal(DayKind.Workday, cnParsed[3].Kind);          // 10/10 调休补班

        const string timorJson = """
            {
              "code": 0,
              "holiday": {
                "10-01": { "holiday": true, "name": "国庆节", "wage": 3, "date": "2026-10-01" },
                "10-05": { "holiday": true, "name": "国庆节", "wage": 2, "date": "2026-10-05" },
                "10-10": { "holiday": false, "name": "国庆节后补班", "wage": 1, "date": "2026-10-10" }
              }
            }
            """;

        var timorParsed = HolidayCalendarService.ParseTimorHolidayJson(timorJson);
        Assert.Equal(3, timorParsed.Count);
        Assert.Equal(DayKind.StatutoryHoliday, timorParsed[0].Kind);
        Assert.Equal(DayKind.Weekend, timorParsed[1].Kind);
        Assert.Equal(DayKind.Workday, timorParsed[2].Kind);

        var calendar = new HolidayCalendarService();
        calendar.LoadOverrides(timorParsed);
        Assert.Equal(DayKind.StatutoryHoliday, calendar.GetDayKind(new DateOnly(2026, 10, 1)));
        Assert.Equal(DayKind.Weekend, calendar.GetDayKind(new DateOnly(2026, 10, 5)));
        Assert.Equal(DayKind.Workday, calendar.GetDayKind(new DateOnly(2026, 10, 10)));

        // 用户手动覆写优先级最高
        calendar.SetUserOverride(new DateOnly(2026, 10, 1), DayKind.Workday, "公司值班");
        var (kind, name) = calendar.ResolveDay(new DateOnly(2026, 10, 1));
        Assert.Equal(DayKind.Workday, kind);
        Assert.Equal("公司值班", name);
    }

    [Fact]
    public void SchemaV2Migration_ClearsLegacySyncedHolidays_PreservesUserOverrides()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "WorkTimeMigration_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var dbPath = Path.Combine(tempDir, "legacy.sqlite");
            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE holiday_override (
                        date TEXT PRIMARY KEY,
                        kind INTEGER NOT NULL,
                        name TEXT NOT NULL DEFAULT '',
                        is_user_override INTEGER NOT NULL DEFAULT 0
                    );
                    INSERT INTO holiday_override (date, kind, name, is_user_override)
                    VALUES ('2026-10-05', 1, '国庆节', 0);
                    INSERT INTO holiday_override (date, kind, name, is_user_override)
                    VALUES ('2026-12-25', 1, '手动假期', 1);
                    PRAGMA user_version = 0;
                    """;
                cmd.ExecuteNonQuery();
            }

            var db = new AttendanceDatabase(dbPath);
            var entries = db.GetAllHolidayEntries();
            Assert.Single(entries);
            Assert.Equal(new DateOnly(2026, 12, 25), entries[0].Date);
            Assert.True(entries[0].IsUserOverride);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
