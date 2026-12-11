using WorkTime.Models;

namespace WorkTime.Services;

/// <summary>
/// 秒级时间区间集合运算与下班时间推算引擎（纯函数）。
/// </summary>
public static class IntervalMath
{
    public static readonly TimeSpan StandardDailyHours = TimeSpan.FromHours(8);

    /// <summary>基准 8 小时区间：[08:00, 12:00) ∪ [13:30, 17:30)。</summary>
    public static readonly IReadOnlyList<TimeInterval> StandardWorkIntervals =
    [
        new(TimeSpan.FromHours(8), TimeSpan.FromHours(12)),
        new(new TimeSpan(13, 30, 0), new TimeSpan(17, 30, 0))
    ];

    /// <summary>核心工时区间：[09:00, 12:00) ∪ [13:30, 17:30)。</summary>
    public static readonly IReadOnlyList<TimeInterval> CoreWorkIntervals =
    [
        new(TimeSpan.FromHours(9), TimeSpan.FromHours(12)),
        new(new TimeSpan(13, 30, 0), new TimeSpan(17, 30, 0))
    ];

    /// <summary>休息区间（永远不计工时）：[12:00, 13:30) ∪ [17:30, 18:00)。</summary>
    public static readonly IReadOnlyList<TimeInterval> RestIntervals =
    [
        new(TimeSpan.FromHours(12), new TimeSpan(13, 30, 0)),
        new(new TimeSpan(17, 30, 0), TimeSpan.FromHours(18))
    ];

    public static readonly TimeSpan CoreStart = TimeSpan.FromHours(9);
    public static readonly TimeSpan CoreEnd = new(17, 30, 0);

    /// <summary>
    /// 合并重叠或相邻的区间，并截断到秒精度。
    /// </summary>
    public static List<TimeInterval> Normalize(IEnumerable<TimeInterval> intervals)
    {
        var valid = intervals
            .Select(i => new TimeInterval(
                TimeInterval.TruncateToSeconds(i.Start),
                TimeInterval.TruncateToSeconds(i.End)))
            .Where(i => !i.IsEmpty)
            .OrderBy(i => i.Start)
            .ThenBy(i => i.End)
            .ToList();

        if (valid.Count <= 1)
        {
            return valid;
        }

        var merged = new List<TimeInterval>(valid.Count) { valid[0] };
        for (var idx = 1; idx < valid.Count; idx++)
        {
            var current = valid[idx];
            var last = merged[^1];
            if (current.Start <= last.End)
            {
                merged[^1] = new TimeInterval(last.Start, current.End > last.End ? current.End : last.End);
            }
            else
            {
                merged.Add(current);
            }
        }

        return merged;
    }

    public static List<TimeInterval> Union(
        IEnumerable<TimeInterval> first,
        IEnumerable<TimeInterval> second)
        => Normalize(first.Concat(second));

    public static List<TimeInterval> Intersect(
        IEnumerable<TimeInterval> first,
        IEnumerable<TimeInterval> second)
    {
        var a = Normalize(first);
        var b = Normalize(second);
        var result = new List<TimeInterval>();
        int i = 0, j = 0;

        while (i < a.Count && j < b.Count)
        {
            var start = a[i].Start > b[j].Start ? a[i].Start : b[j].Start;
            var end = a[i].End < b[j].End ? a[i].End : b[j].End;
            if (end > start)
            {
                result.Add(new TimeInterval(start, end));
            }

            if (a[i].End < b[j].End)
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        return result;
    }

    public static List<TimeInterval> Subtract(
        IEnumerable<TimeInterval> source,
        IEnumerable<TimeInterval> toRemove)
    {
        var a = Normalize(source);
        var b = Normalize(toRemove);
        if (a.Count == 0 || b.Count == 0)
        {
            return a;
        }

        var result = new List<TimeInterval>();
        foreach (var seg in a)
        {
            var cursor = seg.Start;
            foreach (var cut in b)
            {
                if (cut.End <= cursor)
                {
                    continue;
                }

                if (cut.Start >= seg.End)
                {
                    break;
                }

                if (cut.Start > cursor)
                {
                    result.Add(new TimeInterval(cursor, cut.Start));
                }

                cursor = cut.End > cursor ? cut.End : cursor;
                if (cursor >= seg.End)
                {
                    break;
                }
            }

            if (cursor < seg.End)
            {
                result.Add(new TimeInterval(cursor, seg.End));
            }
        }

        return result;
    }

    public static TimeSpan TotalDuration(IEnumerable<TimeInterval> intervals)
    {
        var normalized = Normalize(intervals);
        var totalSeconds = 0L;
        foreach (var interval in normalized)
        {
            totalSeconds += (long)interval.Duration.TotalSeconds;
        }

        return TimeSpan.FromSeconds(totalSeconds);
    }

    /// <summary>
    /// 推算从 firstPunch 开始，结合已有请假/宽限覆盖区间，凑满 targetDuration 有效工时的最早下班时间。
    /// 若当日考勤窗口内无法完成，返回 null。
    /// </summary>
    public static TimeSpan? FindDepartureTime(
        TimeSpan firstPunch,
        IEnumerable<TimeInterval> creditedLeaveIntervals,
        TimeSpan targetDuration,
        AttendanceRuleConfig? rules = null)
    {
        var dayStart = rules?.DayStartOffset ?? TimeInterval.DayStartOffset;
        var dayEndExclusive = rules?.DayEndExclusiveOffset ?? TimeInterval.DayEndExclusiveOffset;
        var dayEndMax = rules?.DayEndMaxOffset ?? TimeInterval.DayEndMaxOffset;
        IReadOnlyList<TimeInterval> restIntervals = rules?.RestIntervals ?? RestIntervals;

        var start = TimeInterval.TruncateToSeconds(firstPunch);
        if (start < dayStart || start > dayEndMax)
        {
            return null;
        }

        var alreadyCovered = Normalize(creditedLeaveIntervals);
        var remaining = TimeInterval.TruncateToSeconds(targetDuration) - TotalDuration(alreadyCovered);
        if (remaining <= TimeSpan.Zero)
        {
            return start;
        }

        var blocked = Union(restIntervals, alreadyCovered);
        var earnable = Subtract(
            [new TimeInterval(start, dayEndExclusive)],
            blocked);

        foreach (var seg in earnable)
        {
            if (seg.Duration >= remaining)
            {
                var departure = seg.Start + remaining;
                return departure <= dayEndMax ? departure : null;
            }

            remaining -= seg.Duration;
        }

        return null;
    }
}
