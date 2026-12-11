using WorkTime.Models;
using WorkTime.Services;
using Xunit;

namespace WorkTime.Tests;

public class IntervalMathTests
{
    [Fact]
    public void StandardWorkDay_8To1730_MinusLunch_IsExactly8Hours()
    {
        var raw = new TimeInterval(TimeSpan.FromHours(8), new TimeSpan(17, 30, 0));
        var worked = IntervalMath.Subtract([raw], IntervalMath.RestIntervals);
        var duration = IntervalMath.TotalDuration(worked);

        Assert.Equal(TimeSpan.FromHours(8), duration);
    }

    [Fact]
    public void PunchBefore8AM_CountsTowardsEffectiveWorkTime()
    {
        var raw = new TimeInterval(new TimeSpan(7, 45, 30), new TimeSpan(17, 30, 0));
        var worked = IntervalMath.Subtract([raw], IntervalMath.RestIntervals);
        var duration = IntervalMath.TotalDuration(worked);

        // 7:45:30 -> 12:00:00 = 4h 14m 30s; 13:30 -> 17:30 = 4h => 8h 14m 30s
        Assert.Equal(new TimeSpan(8, 14, 30), duration);
    }

    [Fact]
    public void PunchDuringEveningBreak_DoesNotCount1730To1800()
    {
        var raw1 = new TimeInterval(TimeSpan.FromHours(8), new TimeSpan(17, 50, 0));
        Assert.Equal(TimeSpan.FromHours(8), IntervalMath.TotalDuration(IntervalMath.Subtract([raw1], IntervalMath.RestIntervals)));

        var raw2 = new TimeInterval(TimeSpan.FromHours(8), new TimeSpan(18, 15, 25));
        Assert.Equal(new TimeSpan(8, 15, 25), IntervalMath.TotalDuration(IntervalMath.Subtract([raw2], IntervalMath.RestIntervals)));
    }

    [Fact]
    public void CrossMidnightPunch_FromDateTimeAndTryParseOffset_WorkCorrectly()
    {
        var (workDate, offset) = TimeInterval.FromDateTime(new DateTime(2026, 10, 21, 1, 15, 40));
        Assert.Equal(new DateOnly(2026, 10, 20), workDate);
        Assert.Equal(new TimeSpan(25, 15, 40), offset);
        Assert.Equal("次日 01:15:40", TimeInterval.FormatOffset(offset));

        Assert.True(TimeInterval.TryParseOffset("次日 01:15:40", out var parsed1));
        Assert.Equal(new TimeSpan(25, 15, 40), parsed1);

        Assert.True(TimeInterval.TryParseOffset("01:15:40", out var parsed2));
        Assert.Equal(new TimeSpan(25, 15, 40), parsed2);
    }

    [Fact]
    public void FindDepartureTime_FlexibleStart0830_Returns1830()
    {
        var departure = IntervalMath.FindDepartureTime(
            new TimeSpan(8, 30, 0),
            [],
            TimeSpan.FromHours(8));

        Assert.Equal(new TimeSpan(18, 30, 0), departure);
    }

    [Fact]
    public void FindDepartureTime_WithPartialLeave10To12AndStart0900_Returns1900()
    {
        var leave = new[] { new TimeInterval(TimeSpan.FromHours(10), TimeSpan.FromHours(12)) };
        var departure = IntervalMath.FindDepartureTime(
            TimeSpan.FromHours(9),
            leave,
            TimeSpan.FromHours(8));

        // 9-10(1h) + leave 10-12(2h) + 13:30-17:30(4h) + 18:00-19:00(1h) = 8h
        Assert.Equal(TimeSpan.FromHours(19), departure);
    }

    [Fact]
    public void FindDepartureTime_WithPartialLeave8To10AndStart1000_Returns1730()
    {
        var leave = new[] { new TimeInterval(TimeSpan.FromHours(8), TimeSpan.FromHours(10)) };
        var departure = IntervalMath.FindDepartureTime(
            TimeSpan.FromHours(10),
            leave,
            TimeSpan.FromHours(8));

        Assert.Equal(new TimeSpan(17, 30, 0), departure);
    }

    [Fact]
    public void CustomDayWindowStart_FromDateTimeAndTryParseOffset_WorkCorrectly()
    {
        var dayStart = TimeSpan.FromHours(6); // 有效打卡日窗口：06:00:00 ~ 次日 05:59:59

        var (prevWorkDate, prevOffset) = TimeInterval.FromDateTime(new DateTime(2026, 10, 21, 5, 30, 0), dayStart);
        Assert.Equal(new DateOnly(2026, 10, 20), prevWorkDate);
        Assert.Equal(new TimeSpan(29, 30, 0), prevOffset);

        var (currWorkDate, currOffset) = TimeInterval.FromDateTime(new DateTime(2026, 10, 21, 6, 0, 0), dayStart);
        Assert.Equal(new DateOnly(2026, 10, 21), currWorkDate);
        Assert.Equal(TimeSpan.FromHours(6), currOffset);

        Assert.True(TimeInterval.TryParseOffset("05:30:00", out var parsed, dayStart));
        Assert.Equal(new TimeSpan(29, 30, 0), parsed);
    }
}
