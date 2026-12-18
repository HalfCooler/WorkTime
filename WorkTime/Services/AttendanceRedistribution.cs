using WorkTime.Models;

namespace WorkTime.Services;

/// <summary>
/// 日考勤展示用的超额补齐欠工时（纯函数，不改动实际记录）。
/// </summary>
public static class AttendanceRedistribution
{
    public readonly record struct DayHoursSnapshot(
        DateOnly Date,
        TimeSpan CreditedWorkTime,
        TimeSpan RequiredWorkTime,
        TimeSpan AnomalyDuration);

    public sealed record FillDeficitResult(
        IReadOnlyDictionary<DateOnly, TimeSpan> DisplayCreditedWorkTime,
        TimeSpan RemainingExcess,
        TimeSpan TotalExcessPeeled,
        TimeSpan TotalDeficitFilled);

    /// <summary>
    /// 先取出截止日（含）内超过当日应出勤工时（RequiredWorkTime）的部分，再按日期从头到尾逐日补齐欠工时；
    /// 补不完的超额作为 RemainingExcess（可继续抵消）。
    /// 欠工时按 HR 口径：max(0, Required - Credited - Anomaly)，异常时段与请假扣减均不靠加班冲抵。
    /// </summary>
    public static FillDeficitResult FillDeficitsWithExcess(
        IReadOnlyList<DayHoursSnapshot> days,
        TimeSpan standardDailyHours,
        DateOnly cutoffDate)
    {
        if (standardDailyHours < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(standardDailyHours));
        }

        var ordered = days
            .Where(d => d.Date <= cutoffDate && (d.RequiredWorkTime > TimeSpan.Zero || d.CreditedWorkTime > TimeSpan.Zero))
            .OrderBy(d => d.Date)
            .ToList();

        if (ordered.Count == 0)
        {
            return new FillDeficitResult(
                new Dictionary<DateOnly, TimeSpan>(),
                TimeSpan.Zero,
                TimeSpan.Zero,
                TimeSpan.Zero);
        }

        var displaySeconds = new long[ordered.Count];
        long poolSeconds = 0;
        long peeledSeconds = 0;

        for (var i = 0; i < ordered.Count; i++)
        {
            var credited = Math.Max(0L, (long)Math.Round(ordered[i].CreditedWorkTime.TotalSeconds));
            var required = Math.Max(0L, (long)Math.Round(ordered[i].RequiredWorkTime.TotalSeconds));
            if (credited > required)
            {
                var excess = credited - required;
                poolSeconds += excess;
                peeledSeconds += excess;
                displaySeconds[i] = required;
            }
            else
            {
                displaySeconds[i] = credited;
            }
        }

        long filledSeconds = 0;
        for (var i = 0; i < ordered.Count; i++)
        {
            if (poolSeconds <= 0)
            {
                break;
            }

            var required = Math.Max(0L, (long)Math.Round(ordered[i].RequiredWorkTime.TotalSeconds));
            var anomaly = Math.Max(0L, (long)Math.Round(ordered[i].AnomalyDuration.TotalSeconds));
            var targetCredited = Math.Max(0L, required - anomaly);
            var need = targetCredited - displaySeconds[i];
            if (need <= 0)
            {
                continue;
            }

            var fill = Math.Min(need, poolSeconds);
            displaySeconds[i] += fill;
            poolSeconds -= fill;
            filledSeconds += fill;
        }

        var display = new Dictionary<DateOnly, TimeSpan>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var original = Math.Max(0L, (long)Math.Round(ordered[i].CreditedWorkTime.TotalSeconds));
            if (displaySeconds[i] != original)
            {
                display[ordered[i].Date] = TimeSpan.FromSeconds(displaySeconds[i]);
            }
        }

        return new FillDeficitResult(
            display,
            TimeSpan.FromSeconds(poolSeconds),
            TimeSpan.FromSeconds(peeledSeconds),
            TimeSpan.FromSeconds(filledSeconds));
    }
}
