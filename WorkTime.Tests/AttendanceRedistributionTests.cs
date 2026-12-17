using WorkTime.Services;
using Xunit;

namespace WorkTime.Tests;

public class AttendanceRedistributionTests
{
    private static readonly TimeSpan EightHours = TimeSpan.FromHours(8);

    [Fact]
    public void FillDeficits_Empty_ReturnsZeroRemaining()
    {
        var result = AttendanceRedistribution.FillDeficitsWithExcess(
            [],
            EightHours,
            new DateOnly(2026, 12, 17));

        Assert.Empty(result.DisplayCreditedWorkTime);
        Assert.Equal(TimeSpan.Zero, result.RemainingExcess);
    }

    [Fact]
    public void FillDeficits_PeelsExcessAndFillsEarlierDaysFirst()
    {
        // 12/1: 6h（欠 2h），12/2: 10h（溢 2h），12/3: 7h（欠 1h）；截止 12/3
        // 先抽出 2h，再按日补：12/1 补满 2h → 8h；池空，12/3 仍 7h
        var days = new[]
        {
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 1), TimeSpan.FromHours(6), EightHours, TimeSpan.Zero),
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 2), TimeSpan.FromHours(10), EightHours, TimeSpan.Zero),
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 3), TimeSpan.FromHours(7), EightHours, TimeSpan.Zero)
        };

        var result = AttendanceRedistribution.FillDeficitsWithExcess(
            days,
            EightHours,
            new DateOnly(2026, 12, 3));

        Assert.Equal(TimeSpan.FromHours(8), result.DisplayCreditedWorkTime[new DateOnly(2026, 12, 1)]);
        Assert.Equal(TimeSpan.FromHours(8), result.DisplayCreditedWorkTime[new DateOnly(2026, 12, 2)]);
        Assert.False(result.DisplayCreditedWorkTime.ContainsKey(new DateOnly(2026, 12, 3)));
        Assert.Equal(TimeSpan.Zero, result.RemainingExcess);
        Assert.Equal(TimeSpan.FromHours(2), result.TotalDeficitFilled);
    }

    [Fact]
    public void FillDeficits_IgnoresDaysAfterCutoff()
    {
        // 截止只到 12/1：12/1 欠 1h 但池中无超额（12/3 溢 3h 在截止后，不进入）
        var days = new[]
        {
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 1), TimeSpan.FromHours(7), EightHours, TimeSpan.Zero),
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 2), TimeSpan.FromHours(7), EightHours, TimeSpan.Zero),
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 3), TimeSpan.FromHours(11), EightHours, TimeSpan.Zero)
        };

        var result = AttendanceRedistribution.FillDeficitsWithExcess(
            days,
            EightHours,
            new DateOnly(2026, 12, 1));

        Assert.Empty(result.DisplayCreditedWorkTime);
        Assert.Equal(TimeSpan.Zero, result.RemainingExcess);
        Assert.Equal(TimeSpan.Zero, result.TotalExcessPeeled);
    }

    [Fact]
    public void FillDeficits_IncludesOverflowThroughCutoff_ShowsRemainingAfterFill()
    {
        // 12/1 欠 1h，12/2 溢 4h；截止 12/2 → 补 1h 后还剩 3h
        var days = new[]
        {
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 1), TimeSpan.FromHours(7), EightHours, TimeSpan.Zero),
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 2), TimeSpan.FromHours(12), EightHours, TimeSpan.Zero)
        };

        var result = AttendanceRedistribution.FillDeficitsWithExcess(
            days,
            EightHours,
            new DateOnly(2026, 12, 2));

        Assert.Equal(TimeSpan.FromHours(8), result.DisplayCreditedWorkTime[new DateOnly(2026, 12, 1)]);
        Assert.Equal(TimeSpan.FromHours(8), result.DisplayCreditedWorkTime[new DateOnly(2026, 12, 2)]);
        Assert.Equal(TimeSpan.FromHours(3), result.RemainingExcess);
    }

    [Fact]
    public void FillDeficits_AnomalyDuration_CannotBeOffsetByExcess()
    {
        // 计入 5h + 异常 2h，Required 8h => 仅欠 1h 可补；超额 3h 补 1h 后剩 2h
        var days = new[]
        {
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 1), TimeSpan.FromHours(5), EightHours, TimeSpan.FromHours(2)),
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 2), TimeSpan.FromHours(11), EightHours, TimeSpan.Zero)
        };

        var result = AttendanceRedistribution.FillDeficitsWithExcess(
            days,
            EightHours,
            new DateOnly(2026, 12, 2));

        Assert.Equal(TimeSpan.FromHours(6), result.DisplayCreditedWorkTime[new DateOnly(2026, 12, 1)]);
        Assert.Equal(TimeSpan.FromHours(8), result.DisplayCreditedWorkTime[new DateOnly(2026, 12, 2)]);
        Assert.Equal(TimeSpan.FromHours(2), result.RemainingExcess);
    }

    [Fact]
    public void FillDeficits_FullAnomalyDay_IsNotFilled()
    {
        // 旷工：Credited 0 + Anomaly 8，不可用加班补
        var days = new[]
        {
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 1), TimeSpan.Zero, EightHours, EightHours),
            new AttendanceRedistribution.DayHoursSnapshot(new DateOnly(2026, 12, 2), TimeSpan.FromHours(10), EightHours, TimeSpan.Zero)
        };

        var result = AttendanceRedistribution.FillDeficitsWithExcess(
            days,
            EightHours,
            new DateOnly(2026, 12, 2));

        Assert.False(result.DisplayCreditedWorkTime.ContainsKey(new DateOnly(2026, 12, 1)));
        Assert.Equal(TimeSpan.FromHours(8), result.DisplayCreditedWorkTime[new DateOnly(2026, 12, 2)]);
        Assert.Equal(TimeSpan.FromHours(2), result.RemainingExcess);
    }
}
