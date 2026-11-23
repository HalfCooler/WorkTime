using WorkTime.Models;
using WorkTime.Services;
using Xunit;

namespace WorkTime.Tests;

public class AttendanceCalculatorTests
{
    private static AttendanceCalculator CreateCalculator() => new(new HolidayCalendarService());

    /// <summary>
    /// 真实实习生津贴明细回归用例：
    /// 2026年10月：法定节假日（三倍工资）仅 10/1、10/2、10/3 共 3 天（10/4-10/7 为双休日/调休休息日），
    /// 正常工作日 17 天 + 10/10 调休补班 1 天 => 计薪日 = 3 + 17 + 1 = 21 天。
    /// 10月15日入职（入职首日免打卡且不算津贴），应打卡 11 天；
    /// 请假 2.5 天，实际上班 = 8.5 天；
    /// 税前津贴 = 8.5 / 21 * 9000 = 3642.86；
    /// 预扣个税 = (3642.86 - 800) * 20% = 568.57；
    /// 实际到手 = 3074.29。
    /// </summary>
    [Fact]
    public void October2026_JoinedOct15_With2Point5LeaveDays_MatchesExactPayslip3074Point29()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 10, 15),
            MonthlyAllowance = 9000m,
            HousingSubsidy = 0m
        };

        var records = new Dictionary<DateOnly, DailyAttendance>
        {
            // 2 天全天请假
            [new DateOnly(2026, 10, 19)] = new DailyAttendance { WorkDate = new DateOnly(2026, 10, 19), IsFullDayLeave = true },
            [new DateOnly(2026, 10, 20)] = new DailyAttendance { WorkDate = new DateOnly(2026, 10, 20), IsFullDayLeave = true },
            // 0.5 天请假（下午 13:30-17:30，上午 08:00-12:00 正常打卡）
            [new DateOnly(2026, 10, 21)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 10, 21),
                FirstPunch = TimeSpan.FromHours(8),
                LastPunch = TimeSpan.FromHours(12),
                AnomalyResolved = true,
                LeaveSegments =
                [
                    new LeaveSegment
                    {
                        WorkDate = new DateOnly(2026, 10, 21),
                        StartOffset = new TimeSpan(13, 30, 0),
                        EndOffset = new TimeSpan(17, 30, 0)
                    }
                ]
            }
        };

        // 其余 8 个应打卡工作日（除入职首日 10/15 与请假日外）均正常 8:00-17:30 满勤打卡
        var workedDates = new[]
        {
            new DateOnly(2026, 10, 16),
            new DateOnly(2026, 10, 22), new DateOnly(2026, 10, 23),
            new DateOnly(2026, 10, 26), new DateOnly(2026, 10, 27), new DateOnly(2026, 10, 28),
            new DateOnly(2026, 10, 29), new DateOnly(2026, 10, 30)
        };
        foreach (var d in workedDates)
        {
            records[d] = new DailyAttendance
            {
                WorkDate = d,
                FirstPunch = TimeSpan.FromHours(8),
                LastPunch = new TimeSpan(17, 30, 0)
            };
        }

        // 在 11 月复盘 10 月完整结算
        var summary = calc.CalculateMonthSummary(profile, 2026, 10, records, referenceToday: new DateOnly(2026, 11, 1));

        Assert.Equal(21, summary.PayDays);                  // 3 法定节假日 + 17 正常工作日 + 1 调休补班
        Assert.Equal(0, summary.ActiveStatutoryHolidays);   // 入职前国庆法定节假日不享受带薪
        Assert.Equal(11, summary.ActiveWorkdays);           // 应打卡 11 天（入职首日 10/15 不算津贴）
        Assert.Equal(TimeSpan.Zero, summary.NetBalanceSoFar);
        Assert.Equal(2.5m, summary.LeaveDeductionDays);
        Assert.Equal(0m, summary.DeficitDeductionDays);
        Assert.Equal(8.5m, summary.ExpectedAttendanceDays);
        Assert.Equal(3642.86m, summary.ExpectedPreTaxPay);
        Assert.Equal(568.57m, summary.EstimatedTax);
        Assert.Equal(3074.29m, summary.EstimatedAfterTaxPay);
        Assert.Equal(0, summary.PendingAnomalyCount);
        Assert.Null(summary.AverageDailyWorkTimeNeeded);
    }

    [Fact]
    public void October2026_FullMonthEmployed_Includes3StatutoryHolidaysAndHousingSubsidy()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 9, 1),
            MonthlyAllowance = 9000m,
            HousingSubsidy = 1000m
        };

        var records = new Dictionary<DateOnly, DailyAttendance>();
        var calendar = new HolidayCalendarService();
        for (var day = 1; day <= 31; day++)
        {
            var d = new DateOnly(2026, 10, day);
            if (calendar.GetDayKind(d) == DayKind.Workday)
            {
                records[d] = new DailyAttendance
                {
                    WorkDate = d,
                    FirstPunch = TimeSpan.FromHours(8),
                    LastPunch = new TimeSpan(17, 30, 0)
                };
            }
        }

        var summary = calc.CalculateMonthSummary(profile, 2026, 10, records, referenceToday: new DateOnly(2026, 11, 1));

        Assert.Equal(21, summary.PayDays);
        Assert.Equal(3, summary.ActiveStatutoryHolidays);
        Assert.Equal(18, summary.ActiveWorkdays);
        Assert.Equal(21.0m, summary.ExpectedAttendanceDays);
        Assert.Equal(10000.00m, summary.ExpectedPreTaxPay);
        Assert.Equal(1600.00m, summary.EstimatedTax);
        Assert.Equal(8400.00m, summary.EstimatedAfterTaxPay);
    }

    [Fact]
    public void PartialLeave_IncludingFlexible8To9_NoDeficitButAnomalyAndSalaryDeduction()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile { HireDate = new DateOnly(2026, 11, 1) };
        var date = new DateOnly(2026, 11, 10); // 周二

        var record = new DailyAttendance
        {
            WorkDate = date,
            FirstPunch = TimeSpan.FromHours(10),
            LastPunch = new TimeSpan(17, 30, 0),
            LeaveSegments =
            [
                new LeaveSegment
                {
                    WorkDate = date,
                    StartOffset = TimeSpan.FromHours(8),
                    EndOffset = TimeSpan.FromHours(10)
                }
            ]
        };

        var result = calc.CalculateDay(profile, date, record, referenceToday: new DateOnly(2026, 11, 11));

        Assert.Equal(TimeSpan.FromHours(6), result.PunchedWorkTime);
        Assert.Equal(TimeSpan.FromHours(2), result.LeaveCreditedTime);
        Assert.Equal(TimeSpan.FromHours(8), result.CreditedWorkTime);
        Assert.Equal(TimeSpan.Zero, result.NetDelta);
        Assert.Equal(0.25m, result.LeaveSalaryDeductionDays);
        Assert.Equal(0.75m, result.BaseSalaryAttendanceDays);
        Assert.Equal(AnomalyFlags.PartialLeave, result.Anomalies); // 9-10 被请假覆盖，不算 Late，仅 PartialLeave
        Assert.True(result.HasPendingAnomaly);
    }

    [Fact]
    public void PartialLeave_ExcludingFlexible8To9_Counts8To9AsDeficitAndFlagsAnomaly()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile { HireDate = new DateOnly(2026, 11, 1) };
        var date = new DateOnly(2026, 11, 10); // 周二

        var record = new DailyAttendance
        {
            WorkDate = date,
            FirstPunch = TimeSpan.FromHours(9),
            LastPunch = new TimeSpan(17, 30, 0),
            LeaveSegments =
            [
                new LeaveSegment
                {
                    WorkDate = date,
                    StartOffset = TimeSpan.FromHours(10),
                    EndOffset = TimeSpan.FromHours(12)
                }
            ]
        };

        var result = calc.CalculateDay(profile, date, record, referenceToday: new DateOnly(2026, 11, 11));

        Assert.Equal(TimeSpan.FromHours(2), result.LeaveCreditedTime);
        Assert.Equal(TimeSpan.FromHours(7), result.CreditedWorkTime);
        Assert.Equal(TimeSpan.FromHours(-1), result.NetDelta); // 8:00-9:00 计入 1h 欠工时
        Assert.Equal(0.25m, result.LeaveSalaryDeductionDays);
        Assert.Equal(AnomalyFlags.PartialLeave, result.Anomalies);
    }

    [Fact]
    public void OvertimeOnAnotherDay_OffsetsDeficit_OnlyLeaveDeductedFromSalary()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 11, 2),
            LeaveDate = new DateOnly(2026, 11, 4), // 仅在职 3 个工作日：11/2(入职), 11/3, 11/4
            MonthlyAllowance = 8400m               // 2026年11月有 21 个工作日(计薪天=21) -> 日薪 400
        };

        var records = new Dictionary<DateOnly, DailyAttendance>
        {
            // 11/3: 请假 10-12，9:00-17:30 打卡 => 欠 1h 工时 + 0.25天请假扣薪
            [new DateOnly(2026, 11, 3)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 11, 3),
                FirstPunch = TimeSpan.FromHours(9),
                LastPunch = new TimeSpan(17, 30, 0),
                LeaveSegments =
                [
                    new LeaveSegment
                    {
                        WorkDate = new DateOnly(2026, 11, 3),
                        StartOffset = TimeSpan.FromHours(10),
                        EndOffset = TimeSpan.FromHours(12)
                    }
                ]
            },
            // 11/4: 8:00 - 19:00 打卡 => 多 1h 工时，正好冲抵 11/3 的 1h 欠工时！
            [new DateOnly(2026, 11, 4)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 11, 4),
                FirstPunch = TimeSpan.FromHours(8),
                LastPunch = TimeSpan.FromHours(19)
            }
        };

        var summary = calc.CalculateMonthSummary(profile, 2026, 11, records, referenceToday: new DateOnly(2026, 11, 30));

        Assert.Equal(21, summary.PayDays);
        Assert.Equal(2, summary.ActiveWorkdays);             // 11/2 入职首日不计入应打卡日，仅 11/3 和 11/4
        Assert.Equal(TimeSpan.Zero, summary.NetBalanceSoFar);
        Assert.Equal(0m, summary.DeficitDeductionDays);
        Assert.Equal(0.25m, summary.LeaveDeductionDays);
        Assert.Equal(1.75m, summary.ExpectedAttendanceDays); // 0.75 + 1 = 1.75
        Assert.Equal(700.00m, summary.ExpectedPreTaxPay);    // 400 * 1.75 = 700
        Assert.Equal(0m, summary.EstimatedTax);              // <= 800 起征点免税
        Assert.Equal(700.00m, summary.EstimatedAfterTaxPay);
    }

    [Fact]
    public void HolidayAndWeekendPunches_DoNotCountTowardsWorkHours()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile { HireDate = new DateOnly(2026, 9, 1) };

        var holidayRecord = new DailyAttendance
        {
            WorkDate = new DateOnly(2026, 10, 2), // 国庆节假日
            FirstPunch = TimeSpan.FromHours(9),
            LastPunch = TimeSpan.FromHours(18)
        };
        var weekendRecord = new DailyAttendance
        {
            WorkDate = new DateOnly(2026, 10, 17), // 普通周六
            FirstPunch = TimeSpan.FromHours(9),
            LastPunch = TimeSpan.FromHours(18)
        };

        var holidayRes = calc.CalculateDay(profile, holidayRecord.WorkDate, holidayRecord, new DateOnly(2026, 10, 20));
        var weekendRes = calc.CalculateDay(profile, weekendRecord.WorkDate, weekendRecord, new DateOnly(2026, 10, 20));

        Assert.Equal(TimeSpan.Zero, holidayRes.CreditedWorkTime);
        Assert.Equal(1.0m, holidayRes.BaseSalaryAttendanceDays);

        Assert.Equal(TimeSpan.Zero, weekendRes.CreditedWorkTime);
        Assert.Equal(0m, weekendRes.BaseSalaryAttendanceDays);
    }

    [Fact]
    public void MidMonth_DeficitExcludesToday_AndSpreadsAcrossRemainingWorkdays()
    {
        var calc = CreateCalculator();
        // 2026年11月：11/2(周一)入职，共21个工作日（11/2..11/30，周一到周五）
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 11, 2),
            MonthlyAllowance = 8400m
        };

        var records = new Dictionary<DateOnly, DailyAttendance>
        {
            // 11/3(周二)：9:00-17:30 => 7h（欠 1h）
            [new DateOnly(2026, 11, 3)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 11, 3),
                FirstPunch = TimeSpan.FromHours(9),
                LastPunch = new TimeSpan(17, 30, 0)
            },
            // 11/4(周三，即“今天”)：仅打上班卡 8:30，未下班
            [new DateOnly(2026, 11, 4)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 11, 4),
                FirstPunch = new TimeSpan(8, 30, 0)
            }
        };

        var summary = calc.CalculateMonthSummary(profile, 2026, 11, records, referenceToday: new DateOnly(2026, 11, 4), includeTodayInStats: false);

        // 截至昨日（11/2入职8h + 11/3实打7h = 15h），净欠 1h，今日不计入欠工时
        Assert.Equal(TimeSpan.FromHours(-1), summary.NetBalanceSoFar);
        Assert.Equal(TimeSpan.FromHours(1), summary.OwedWorkTimeSoFar);
        // 剩余工作日 = 21 - 1(入职) - 1(11/3) = 19 天（含今天11/4）
        Assert.Equal(19, summary.RemainingWorkdaysCount);
        // 剩余总工时 = 19 * 8h + 1h = 153h
        Assert.Equal(TimeSpan.FromHours(153), summary.RemainingWorkTimeToFullAttendance);
        // 均摊 = 153h / 19 = 8h 03m 10s (Ceiling)
        Assert.Equal(TimeSpan.FromSeconds((long)Math.Ceiling(153.0 * 3600 / 19)), summary.AverageDailyWorkTimeNeeded);

        // 今日下班点推算：8:30上班，满8h=18:30，补齐1h欠工时=19:30
        var rec = calc.RecommendDeparture(records[new DateOnly(2026, 11, 4)], summary.NetBalanceSoFar);
        Assert.Equal(new TimeSpan(18, 30, 0), rec.ExactEightHourDeparture);
        Assert.Equal(new TimeSpan(19, 30, 0), rec.ExactCatchUpDeparture);
        Assert.False(rec.EarlyArrivalNeedsCoreHourWait);
    }

    [Fact]
    public void LateAfter9AM_AndEarlyLeaveBefore1730_AreFlaggedAsAnomalies()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile { HireDate = new DateOnly(2026, 11, 1) };
        var date = new DateOnly(2026, 11, 5);

        var record = new DailyAttendance
        {
            WorkDate = date,
            FirstPunch = new TimeSpan(9, 0, 1),
            LastPunch = new TimeSpan(17, 29, 59)
        };

        var result = calc.CalculateDay(profile, date, record, referenceToday: new DateOnly(2026, 11, 6));

        Assert.True(result.Anomalies.HasFlag(AnomalyFlags.Late));
        Assert.True(result.Anomalies.HasFlag(AnomalyFlags.EarlyLeave));
        Assert.True(result.HasPendingAnomaly);
    }

    [Fact]
    public void EarlyArrivalBefore8AM_RecommendsCoreHourWait()
    {
        var calc = CreateCalculator();
        var record = new DailyAttendance
        {
            WorkDate = new DateOnly(2026, 11, 5),
            FirstPunch = new TimeSpan(7, 30, 0)
        };

        var rec = calc.RecommendDeparture(record, TimeSpan.Zero);

        Assert.Equal(TimeSpan.FromHours(17), rec.ExactEightHourDeparture);
        Assert.Equal(new TimeSpan(17, 30, 0), rec.SafeEightHourDeparture);
        Assert.True(rec.EarlyArrivalNeedsCoreHourWait);
    }

    [Fact]
    public void HolidayCalendar_2025And2026_HasExact13StatutoryHolidaysAndCorrectOctober2026()
    {
        var calendar = new HolidayCalendarService();

        var expected2025 = new[]
        {
            new DateOnly(2025, 1, 1),
            new DateOnly(2025, 1, 28), new DateOnly(2025, 1, 29), new DateOnly(2025, 1, 30), new DateOnly(2025, 1, 31),
            new DateOnly(2025, 4, 4),
            new DateOnly(2025, 5, 1), new DateOnly(2025, 5, 2),
            new DateOnly(2025, 5, 31),
            new DateOnly(2025, 10, 1), new DateOnly(2025, 10, 2), new DateOnly(2025, 10, 3),
            new DateOnly(2025, 10, 6)
        };
        var expected2026 = new[]
        {
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 2, 16), new DateOnly(2026, 2, 17), new DateOnly(2026, 2, 18), new DateOnly(2026, 2, 19),
            new DateOnly(2026, 4, 5),
            new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 2),
            new DateOnly(2026, 6, 19),
            new DateOnly(2026, 9, 25),
            new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 2), new DateOnly(2026, 10, 3)
        };

        var builtIn2025 = Enumerable.Range(0, 365).Select(i => new DateOnly(2025, 1, 1).AddDays(i))
            .Where(d => calendar.GetDayKind(d) == DayKind.StatutoryHoliday).ToArray();
        var rule2025 = Enumerable.Range(0, 365).Select(i => new DateOnly(2025, 1, 1).AddDays(i))
            .Where(HolidayCalendarService.IsLegalStatutoryHoliday).ToArray();
        Assert.Equal(expected2025, builtIn2025);
        Assert.Equal(expected2025, rule2025);

        var builtIn2026 = Enumerable.Range(0, 365).Select(i => new DateOnly(2026, 1, 1).AddDays(i))
            .Where(d => calendar.GetDayKind(d) == DayKind.StatutoryHoliday).ToArray();
        var rule2026 = Enumerable.Range(0, 365).Select(i => new DateOnly(2026, 1, 1).AddDays(i))
            .Where(HolidayCalendarService.IsLegalStatutoryHoliday).ToArray();
        Assert.Equal(expected2026, builtIn2026);
        Assert.Equal(expected2026, rule2026);

        // 2026 年 10 月精确核对：10/1-10/3 法定节假日，10/4-10/7 双休/调休休假，10/10 调休补班
        Assert.Equal(DayKind.StatutoryHoliday, calendar.GetDayKind(new DateOnly(2026, 10, 1)));
        Assert.Equal(DayKind.StatutoryHoliday, calendar.GetDayKind(new DateOnly(2026, 10, 2)));
        Assert.Equal(DayKind.StatutoryHoliday, calendar.GetDayKind(new DateOnly(2026, 10, 3)));
        Assert.Equal(DayKind.Weekend, calendar.GetDayKind(new DateOnly(2026, 10, 4)));
        Assert.Equal(DayKind.Weekend, calendar.GetDayKind(new DateOnly(2026, 10, 5)));
        Assert.Equal(DayKind.Weekend, calendar.GetDayKind(new DateOnly(2026, 10, 6)));
        Assert.Equal(DayKind.Weekend, calendar.GetDayKind(new DateOnly(2026, 10, 7)));
        Assert.Equal(DayKind.Workday, calendar.GetDayKind(new DateOnly(2026, 10, 10)));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(800, 0)]
    [InlineData(3642.86, 568.57)]
    [InlineData(4000, 640)]
    [InlineData(4001, 640.16)]
    [InlineData(9000, 1440)]
    [InlineData(30000, 5200)]
    public void LaborRemunerationTax_AllBrackets_CalculateAccurately(decimal preTax, decimal expectedTax)
    {
        Assert.Equal(expectedTax, AttendanceCalculator.CalculateLaborRemunerationTax(preTax));
    }
}
