using System.Text.Json;
using WorkTime.Data;
using WorkTime.Models;

namespace WorkTime.Services;

public sealed class WorkTimeBackupDto
{
    public int SchemaVersion { get; set; } = 4;
    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.Now;
    public InternProfile Profile { get; set; } = new();
    public List<DailyAttendance> Records { get; set; } = [];
    public List<HolidayEntry> HolidayOverrides { get; set; } = [];
}

/// <summary>
/// 全量考勤数据的 JSON 备份导出与导入恢复服务。
/// </summary>
public static class DataExportService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string ExportToJson(AttendanceDatabase database)
    {
        var dto = new WorkTimeBackupDto
        {
            SchemaVersion = 4,
            ExportedAt = DateTimeOffset.Now,
            Profile = database.GetProfile(),
            Records = database.GetAllAttendance(),
            HolidayOverrides = database.GetAllHolidayEntries()
        };

        return JsonSerializer.Serialize(dto, SerializerOptions);
    }

    public static WorkTimeBackupDto ImportFromJson(AttendanceDatabase database, string json)
    {
        var dto = JsonSerializer.Deserialize<WorkTimeBackupDto>(json, SerializerOptions)
                  ?? throw new InvalidDataException("备份文件格式无效。");

        if (dto.Profile is null)
        {
            throw new InvalidDataException("备份文件缺少个人档案数据。");
        }

        dto.Profile.RuleConfig ??= AttendanceRuleConfig.CreateDefault();

        var holidays = dto.HolidayOverrides ?? [];
        if (dto.SchemaVersion < 2)
        {
            // 兼容旧版 v1 备份：修正非手动覆写的调休连休日期（非三倍工资法定节假日归类为双休日）
            foreach (var entry in holidays)
            {
                if (!entry.IsUserOverride &&
                    entry.Kind == DayKind.StatutoryHoliday &&
                    !HolidayCalendarService.IsLegalStatutoryHoliday(entry.Date))
                {
                    entry.Kind = DayKind.Weekend;
                }
            }
        }

        database.ReplaceAllData(
            dto.Profile,
            dto.Records ?? [],
            holidays);

        return dto;
    }

    public static string GetDefaultBackupDirectory()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(docs))
        {
            docs = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        var dir = Path.Combine(docs, "WorkTimeBackups");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
