namespace WorkTime.Models;

/// <summary>
/// 日期三分类：工作日（含调休补班）、法定节假日（仅限三倍工资法定日）、双休日（含周末与调休连休）。
/// </summary>
public enum DayKind
{
    /// <summary>正常工作日或调休补班日：需打卡满 8h，计入计薪日。</summary>
    Workday = 0,

    /// <summary>法定节假日（三倍工资）：不打卡（打卡不计工时），计入计薪日，在职期间自动计入实际出勤天数。</summary>
    StatutoryHoliday = 1,

    /// <summary>双休日（普通周末及调休/补休形成的非三倍工资休息日）：不打卡、不计工时、不计计薪日、不计实际出勤天数。</summary>
    Weekend = 2
}
