using WorkTime.Data;
using WorkTime.Models;

namespace WorkTime.Services;

/// <summary>
/// 应用级状态与服务协调器，串联 SQLite、节假日日历与考勤计算引擎。
/// </summary>
public sealed class AppStateService
{
    public AttendanceDatabase Database { get; }
    public HolidayCalendarService Calendar { get; }
    public AttendanceCalculator Calculator { get; }

    public InternProfile Profile { get; private set; } = new();

    public event Action? DataChanged;

    public AppStateService(string? databasePath = null)
    {
        Database = new AttendanceDatabase(databasePath);
        Calendar = new HolidayCalendarService();
        Calculator = new AttendanceCalculator(Calendar);

        ReloadFromDatabase();
    }

    public void ReloadFromDatabase()
    {
        Profile = Database.GetProfile();
        Calendar.LoadOverrides(Database.GetAllHolidayEntries());
        DataChanged?.Invoke();
    }

    public DateOnly GetCurrentWorkDate()
        => TimeInterval.FromDateTime(DateTime.Now, Profile.RuleConfig?.DayStartOffset).WorkDate;

    public (DateOnly WorkDate, TimeSpan Offset) GetCurrentWorkTimestamp()
        => TimeInterval.FromDateTime(DateTime.Now, Profile.RuleConfig?.DayStartOffset);

    public DailyAttendance? GetAttendance(DateOnly workDate)
        => Database.GetAttendance(workDate);

    public Dictionary<DateOnly, DailyAttendance> GetMonthRecords(int year, int month)
    {
        var start = new DateOnly(year, month, 1);
        var end = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        return Database.GetAttendanceRange(start, end);
    }

    public Dictionary<DateOnly, DailyAttendance> GetRangeRecords(DateOnly start, DateOnly end)
        => Database.GetAttendanceRange(start, end);

    public void SaveProfile(InternProfile profile)
    {
        Database.SaveProfile(profile);
        Profile = profile;
        DataChanged?.Invoke();
    }

    public void SaveAttendance(DailyAttendance record)
    {
        Database.SaveAttendance(record);
        DataChanged?.Invoke();
    }

    public void DeleteAttendance(DateOnly workDate)
    {
        Database.DeleteAttendance(workDate);
        DataChanged?.Invoke();
    }

    public void SetHolidayOverride(DateOnly date, DayKind kind, string name = "")
    {
        Calendar.SetUserOverride(date, kind, name);
        var (_, resolvedName) = Calendar.ResolveDay(date);
        Database.UpsertHolidayEntry(new HolidayEntry
        {
            Date = date,
            Kind = kind,
            Name = resolvedName,
            IsUserOverride = true
        });
        DataChanged?.Invoke();
    }

    public void ClearHolidayOverride(DateOnly date)
    {
        Calendar.ClearUserOverride(date);
        Database.DeleteHolidayOverride(date);
        DataChanged?.Invoke();
    }

    public async Task<int> SyncHolidaysOnlineAsync(int year, CancellationToken cancellationToken = default)
    {
        var synced = await Calendar.SyncYearOnlineAsync(year, cancellationToken: cancellationToken);
        Database.UpsertSyncedHolidays(synced);
        Calendar.LoadOverrides(Database.GetAllHolidayEntries());
        DataChanged?.Invoke();
        return synced.Count;
    }

    public string ExportBackupJson() => DataExportService.ExportToJson(Database);

    public void ImportBackupJson(string json)
    {
        DataExportService.ImportFromJson(Database, json);
        ReloadFromDatabase();
    }
}
