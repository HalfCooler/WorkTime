using System.Globalization;

namespace WorkTime.Models;

/// <summary>
/// 相对考勤日 00:00:00 的半开时间区间 [Start, End)，精确到秒。
/// 考勤日有效范围为 [05:00:00, 29:00:00)（即当日 05:00:00 至次日 04:59:59）。
/// </summary>
public readonly record struct TimeInterval(TimeSpan Start, TimeSpan End)
{
    public bool IsEmpty => End <= Start;

    public TimeSpan Duration => IsEmpty ? TimeSpan.Zero : End - Start;

    public static readonly TimeSpan DayStartOffset = TimeSpan.FromHours(5);
    public static readonly TimeSpan DayEndExclusiveOffset = TimeSpan.FromHours(29); // 次日 05:00:00 (04:59:59 + 1s)
    public static readonly TimeSpan DayEndMaxOffset = new(28, 59, 59);

    /// <summary>
    /// 截断到秒精度。
    /// </summary>
    public static TimeSpan TruncateToSeconds(TimeSpan value)
        => TimeSpan.FromSeconds((long)Math.Floor(value.TotalSeconds));

    /// <summary>
    /// 将真实本地时间转换为所属考勤日与相对偏移量（默认 05:00-次日04:59归属同一考勤日，可指定自定义起始偏移）。
    /// </summary>
    public static (DateOnly WorkDate, TimeSpan Offset) FromDateTime(DateTime localTime, TimeSpan? dayStartOffset = null)
    {
        var windowStart = dayStartOffset ?? DayStartOffset;
        var timeOfDay = new TimeSpan(localTime.Hour, localTime.Minute, localTime.Second);
        if (timeOfDay < windowStart)
        {
            var prevDate = DateOnly.FromDateTime(localTime.Date.AddDays(-1));
            return (prevDate, timeOfDay + TimeSpan.FromHours(24));
        }

        return (DateOnly.FromDateTime(localTime.Date), timeOfDay);
    }

    /// <summary>
    /// 格式化偏移量为易读文本（跨零点显示为“次日 HH:mm:ss”）。
    /// </summary>
    public static string FormatOffset(TimeSpan? offset, bool includeSeconds = true)
    {
        if (offset is null)
        {
            return "--:--" + (includeSeconds ? ":--" : "");
        }

        var value = TruncateToSeconds(offset.Value);
        var isNextDay = value >= TimeSpan.FromHours(24);
        var display = isNextDay ? value - TimeSpan.FromHours(24) : value;
        var text = includeSeconds
            ? $"{(int)display.TotalHours:00}:{display.Minutes:00}:{display.Seconds:00}"
            : $"{(int)display.TotalHours:00}:{display.Minutes:00}";
        return isNextDay ? $"次日 {text}" : text;
    }

    /// <summary>
    /// 解析用户输入的时间文本，支持 "08:30"、"08:30:15"、"25:10:00"、"次日 01:10:00"、"+01:10"。
    /// </summary>
    public static bool TryParseOffset(string? input, out TimeSpan result, TimeSpan? dayStartOffset = null)
    {
        var windowStart = dayStartOffset ?? DayStartOffset;
        var windowMax = windowStart + TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1);

        result = default;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var text = input.Trim();
        var nextDay = false;
        if (text.StartsWith("次日", StringComparison.Ordinal))
        {
            nextDay = true;
            text = text[2..].Trim();
        }
        else if (text.StartsWith("+", StringComparison.Ordinal))
        {
            nextDay = true;
            text = text[1..].Trim();
        }

        var parts = text.Split(':');
        if (parts.Length is < 2 or > 3)
        {
            return false;
        }

        if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours) ||
            !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes))
        {
            return false;
        }

        var seconds = 0;
        if (parts.Length == 3 &&
            !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds))
        {
            return false;
        }

        if (hours < 0 || minutes is < 0 or >= 60 || seconds is < 0 or >= 60)
        {
            return false;
        }

        if (nextDay && hours < 24)
        {
            hours += 24;
        }

        var parsed = new TimeSpan(hours, minutes, seconds);

        // 若用户输入早于考勤日窗口起始且未写“次日”，自动视为次日凌晨（属于当前考勤日）
        if (!nextDay && parsed < windowStart)
        {
            parsed += TimeSpan.FromHours(24);
        }

        if (parsed < windowStart || parsed > windowMax)
        {
            return false;
        }

        result = parsed;
        return true;
    }

    /// <summary>
    /// 格式化时长（精确到秒，支持负值）。
    /// </summary>
    public static string FormatDuration(TimeSpan duration, bool showSign = false)
    {
        var truncated = TimeSpan.FromSeconds((long)Math.Round(duration.TotalSeconds, MidpointRounding.AwayFromZero));
        var isNegative = truncated < TimeSpan.Zero;
        var abs = isNegative ? truncated.Negate() : truncated;
        var totalHours = (int)abs.TotalHours;
        var sign = isNegative ? "-" : (showSign && abs > TimeSpan.Zero ? "+" : "");
        return $"{sign}{totalHours}h {abs.Minutes:00}m {abs.Seconds:00}s";
    }
}
