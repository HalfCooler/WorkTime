using System.Text.Json.Serialization;
using WorkTime.Services;

namespace WorkTime.Models;

/// <summary>
/// 实习生弹性工时考勤规则配置（秒级精度，可持久化与自定义）。
/// </summary>
public sealed class AttendanceRuleConfig
{
    /// <summary>考勤日有效打卡窗口起始时间（默认 05:00:00，窗口为 [DayStartOffset, DayStartOffset + 24h)）。</summary>
    public TimeSpan DayStartOffset { get; set; } = TimeSpan.FromHours(5);

    /// <summary>弹性上班起始时间（默认 08:00:00）。</summary>
    public TimeSpan FlexibleStart { get; set; } = TimeSpan.FromHours(8);

    /// <summary>固定核心工时起始时间（默认 09:00:00；弹性时段为 [FlexibleStart, CoreStart)）。</summary>
    public TimeSpan CoreStart { get; set; } = TimeSpan.FromHours(9);

    /// <summary>固定核心工时结束时间（默认 17:30:00）。</summary>
    public TimeSpan CoreEnd { get; set; } = new(17, 30, 0);

    /// <summary>
    /// 早上迟到宽限时长（默认 00:01:59，即 09:01:59 及之前打卡不计迟到且免计欠工时；
    /// 超过宽限则宽限失效，从 CoreStart 起算迟到异常）。
    /// </summary>
    public TimeSpan LateGraceDuration { get; set; } = new(0, 1, 59);

    /// <summary>休息时段列表（永远不计入有效工时，默认 12:00-13:30 与 17:30-18:00）。</summary>
    public List<TimeInterval> RestIntervals { get; set; } =
    [
        new(TimeSpan.FromHours(12), new TimeSpan(13, 30, 0)),
        new(new TimeSpan(17, 30, 0), TimeSpan.FromHours(18))
    ];

    [JsonIgnore]
    public TimeSpan DayEndExclusiveOffset => DayStartOffset + TimeSpan.FromHours(24);

    [JsonIgnore]
    public TimeSpan DayEndMaxOffset => DayEndExclusiveOffset - TimeSpan.FromSeconds(1);

    [JsonIgnore]
    public TimeSpan LateGraceDeadline => CoreStart + LateGraceDuration;

    [JsonIgnore]
    public IReadOnlyList<TimeInterval> StandardWorkIntervals =>
        IntervalMath.Subtract([new TimeInterval(FlexibleStart, CoreEnd)], RestIntervals);

    [JsonIgnore]
    public IReadOnlyList<TimeInterval> CoreWorkIntervals =>
        IntervalMath.Subtract([new TimeInterval(CoreStart, CoreEnd)], RestIntervals);

    [JsonIgnore]
    public TimeSpan StandardDailyHours => IntervalMath.TotalDuration(StandardWorkIntervals);

    public static AttendanceRuleConfig CreateDefault() => new();
}
