namespace WorkTime.Models;

/// <summary>
/// 电子流时段类型：请假（扣薪、不计打卡工时）或外出公干（计入有效打卡时间、不扣薪）。
/// </summary>
public enum LeaveSegmentKind
{
    Leave = 0,
    BusinessTrip = 1
}

/// <summary>
/// 单日内的请假或外出公干时段（相对该考勤日 00:00:00 的起止偏移量）。
/// </summary>
public class LeaveSegment
{
    public long Id { get; set; }

    public DateOnly WorkDate { get; set; }

    public TimeSpan StartOffset { get; set; }

    public TimeSpan EndOffset { get; set; }

    public LeaveSegmentKind Kind { get; set; } = LeaveSegmentKind.Leave;

    public string Note { get; set; } = string.Empty;

    public TimeInterval ToInterval() => new(StartOffset, EndOffset);

    public string KindLabel => Kind == LeaveSegmentKind.BusinessTrip ? "外出公干" : "请假";

    public string DisplayRange =>
        $"{TimeInterval.FormatOffset(StartOffset, includeSeconds: false)} - {TimeInterval.FormatOffset(EndOffset, includeSeconds: false)}";
}

/// <summary>
/// 单日考勤原始记录。
/// </summary>
public class DailyAttendance
{
    public DateOnly WorkDate { get; set; }

    /// <summary>当日第一次打卡时间（偏移量，05:00:00 ~ 28:59:59）。</summary>
    public TimeSpan? FirstPunch { get; set; }

    /// <summary>当日最后一次打卡时间（偏移量，05:00:00 ~ 28:59:59）。</summary>
    public TimeSpan? LastPunch { get; set; }

    /// <summary>是否全天请假（计 8h 请假，直接扣减当日应出勤工时与出勤上限）。</summary>
    public bool IsFullDayLeave { get; set; }

    /// <summary>考勤异常是否已在公司系统中处理完毕。</summary>
    public bool AnomalyResolved { get; set; }

    public string Note { get; set; } = string.Empty;

    public List<LeaveSegment> LeaveSegments { get; set; } = [];
}

/// <summary>
/// 节假日/调休日历覆盖条目（包含内置、在线同步或用户手动设置）。
/// </summary>
public class HolidayEntry
{
    public DateOnly Date { get; set; }

    public DayKind Kind { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>true 表示用户手动覆盖，优先级高于内置与在线同步数据。</summary>
    public bool IsUserOverride { get; set; }
}
