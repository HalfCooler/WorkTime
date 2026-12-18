using WorkTime.Models;
using WorkTime.Services;
using Xunit;

namespace WorkTime.Tests;

public class AttendanceCalculatorTests
{
    private static AttendanceCalculator CreateCalculator() => new(new HolidayCalendarService());

    /// <summary>
    /// 真实实习生津贴明细回归用例（权威数据）：
    /// 2026年11月：无国家法定节假日，周一至周五共 21 个工作日 => 计薪日 = 21 天。
    /// 11月10日（周二）入职（入职首日免打卡但计薪，计 1 天实际出勤），11/11-11/30 应打卡 14 天全勤；
    /// 实际出勤 = 1 + 14 = 15 天；
    /// 税前津贴 = 15 / 21 * 9000 = 6428.57；
    /// 预扣个税 = 6428.57 * 80% * 20% = 1028.57；
    /// 实际到手 = 5400.00。
    /// </summary>
    [Fact]
    public void November2026_JoinedNov10_FullAttendance_MatchesExactPayslip5400()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 11, 10),
            MonthlyAllowance = 9000m,
            HousingSubsidy = 0m
        };

        var records = new Dictionary<DateOnly, DailyAttendance>();
        var calendar = new HolidayCalendarService();
        // 11/10 为入职首日（免打卡计薪）；11/11 起至 11/30 全部工作日满勤打卡
        for (var day = 11; day <= 30; day++)
        {
            var d = new DateOnly(2026, 11, day);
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

        // 在 12 月复盘 11 月完整结算
        var summary = calc.CalculateMonthSummary(profile, 2026, 11, records, referenceToday: new DateOnly(2026, 12, 17));

        Assert.Equal(21, summary.PayDays);
        Assert.Equal(0, summary.ActiveStatutoryHolidays);
        Assert.Equal(14, summary.ActiveWorkdays);           // 11/11-11/30 应打卡 14 天
        Assert.Equal(14, summary.PaidActiveWorkdays);
        Assert.Equal(1, summary.ActiveOnboardingPayDays);   // 11/10 入职首日（外出公干）计薪 1 天
        Assert.Equal(TimeSpan.FromHours(120), summary.TargetWorkTime);
        Assert.Equal(TimeSpan.FromHours(120), summary.CreditedWorkTimeSoFar);
        Assert.Equal(TimeSpan.Zero, summary.NetBalanceSoFar);
        Assert.Equal(0m, summary.LeaveDeductionDays);
        Assert.Equal(0m, summary.DeficitDeductionDays);
        Assert.Equal(15m, summary.ExpectedAttendanceDays);
        Assert.Equal(6428.57m, summary.ExpectedPreTaxPay);
        Assert.Equal(1028.57m, summary.EstimatedTax);
        Assert.Equal(5400.00m, summary.EstimatedAfterTaxPay);
        Assert.Equal(0, summary.PendingAnomalyCount);
        Assert.Null(summary.AverageDailyWorkTimeNeeded);
    }

    /// <summary>
    /// 起薪日晚于入职日：入职之后、起薪之前均不计薪，起薪日算起及之后正常计薪；
    /// 同时入职当天由公司统一维护为全天外出公干（8h 满勤、不欠工时）。
    /// </summary>
    [Fact]
    public void PayStartDateAfterHireDate_DaysBeforePayStartAreUnpaid_AndOnboardingIsBusinessTrip8h()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 11, 10),
            PayStartDate = new DateOnly(2026, 11, 12), // 11/10(入职)与 11/11 不计薪，11/12 起算计薪
            MonthlyAllowance = 9000m,
            HousingSubsidy = 0m
        };

        var records = new Dictionary<DateOnly, DailyAttendance>();
        var calendar = new HolidayCalendarService();
        for (var day = 11; day <= 30; day++)
        {
            var d = new DateOnly(2026, 11, day);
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

        var onboardingDay = calc.CalculateDay(profile, new DateOnly(2026, 11, 10), null, new DateOnly(2026, 12, 1));
        Assert.True(onboardingDay.IsOnboardingDay);
        Assert.True(onboardingDay.IsBeforePayStart);
        Assert.Equal(TimeSpan.FromHours(8), onboardingDay.RequiredWorkTime);
        Assert.Equal(TimeSpan.FromHours(8), onboardingDay.PunchedWorkTime);
        Assert.Equal(TimeSpan.FromHours(8), onboardingDay.CreditedWorkTime);
        Assert.Equal(TimeSpan.Zero, onboardingDay.NetDelta);
        Assert.Equal(0m, onboardingDay.BaseSalaryAttendanceDays);

        var nov11 = calc.CalculateDay(profile, new DateOnly(2026, 11, 11), records[new DateOnly(2026, 11, 11)], new DateOnly(2026, 12, 1));
        Assert.True(nov11.IsBeforePayStart);
        Assert.Equal(0m, nov11.BaseSalaryAttendanceDays);

        var nov12 = calc.CalculateDay(profile, new DateOnly(2026, 11, 12), records[new DateOnly(2026, 11, 12)], new DateOnly(2026, 12, 1));
        Assert.False(nov12.IsBeforePayStart);
        Assert.Equal(1.0m, nov12.BaseSalaryAttendanceDays);

        var summary = calc.CalculateMonthSummary(profile, 2026, 11, records, referenceToday: new DateOnly(2026, 12, 1));
        Assert.Equal(21, summary.PayDays);
        Assert.Equal(14, summary.ActiveWorkdays);          // 11/11-11/30 共 14 天应打卡
        Assert.Equal(13, summary.PaidActiveWorkdays);      // 11/12-11/30 共 13 天计薪
        Assert.Equal(0, summary.ActiveOnboardingPayDays);  // 11/10 在起薪日前，不计薪
        Assert.Equal(13m, summary.ExpectedAttendanceDays);
        Assert.Equal(Math.Round(9000m * 13m / 21m, 2, MidpointRounding.AwayFromZero), summary.ExpectedPreTaxPay);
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

        Assert.Equal(TimeSpan.FromHours(6), result.RequiredWorkTime);
        Assert.Equal(TimeSpan.FromHours(6), result.PunchedWorkTime);
        Assert.Equal(TimeSpan.FromHours(2), result.LeaveCreditedTime);
        Assert.Equal(TimeSpan.FromHours(6), result.CreditedWorkTime);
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

        Assert.Equal(TimeSpan.FromHours(6), result.RequiredWorkTime);
        Assert.Equal(TimeSpan.FromHours(5), result.PunchedWorkTime); // 剔除与 10:00-12:00 请假重叠部分
        Assert.Equal(TimeSpan.FromHours(2), result.LeaveCreditedTime);
        Assert.Equal(TimeSpan.FromHours(5), result.CreditedWorkTime);
        Assert.Equal(TimeSpan.Zero, result.AnomalyDuration);
        Assert.Equal(TimeSpan.FromHours(-1), result.NetDelta); // 8:00-9:00 计入 1h 欠工时
        Assert.Equal(0.25m, result.LeaveSalaryDeductionDays);
        Assert.Equal(AnomalyFlags.PartialLeave, result.Anomalies);
        Assert.True(result.IsOnlyPartialLeaveReminder);
        Assert.False(result.HasCoreAnomaly);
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
        Assert.Equal(2, summary.ActiveWorkdays);             // 11/2 入职首日免打卡，应打卡日为 11/3 和 11/4
        Assert.Equal(1, summary.ActiveOnboardingPayDays);    // 11/2 入职首日计薪 1 天
        Assert.Equal(TimeSpan.Zero, summary.NetBalanceSoFar);
        Assert.Equal(0m, summary.DeficitDeductionDays);
        Assert.Equal(0.25m, summary.LeaveDeductionDays);
        Assert.Equal(2.75m, summary.ExpectedAttendanceDays); // 1(入职首日) + 0.75 + 1 = 2.75
        Assert.Equal(1100.00m, summary.ExpectedPreTaxPay);   // 400 * 2.75 = 1100
        Assert.Equal(60.00m, summary.EstimatedTax);          // (1100 - 800) * 20% = 60
        Assert.Equal(1040.00m, summary.EstimatedAfterTaxPay);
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
    public void LateAfterGraceDeadline_AndEarlyLeaveBefore1730_AreFlaggedAsAnomalies()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile { HireDate = new DateOnly(2026, 11, 1) };
        var date = new DateOnly(2026, 11, 5);

        var record = new DailyAttendance
        {
            WorkDate = date,
            FirstPunch = new TimeSpan(9, 2, 0),
            LastPunch = new TimeSpan(17, 29, 59)
        };

        var result = calc.CalculateDay(profile, date, record, referenceToday: new DateOnly(2026, 11, 6));

        Assert.True(result.Anomalies.HasFlag(AnomalyFlags.Late));
        Assert.True(result.Anomalies.HasFlag(AnomalyFlags.EarlyLeave));
        Assert.Equal(new TimeSpan(0, 2, 1), result.AnomalyDuration); // 09:00:00-09:02:00 (2m) + 17:29:59-17:30:00 (1s)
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
    [InlineData(3000, 440)]
    [InlineData(4000, 640)]
    [InlineData(4001, 640.16)]
    [InlineData(6428.57, 1028.57)]
    [InlineData(9000, 1440)]
    [InlineData(30000, 5200)]
    public void LaborRemunerationTax_AllBrackets_CalculateAccurately(decimal preTax, decimal expectedTax)
    {
        Assert.Equal(expectedTax, AttendanceCalculator.CalculateLaborRemunerationTax(preTax));
    }

    /// <summary>
    /// HR 规则一例 1（FLXF 班次）：
    /// 工作日打卡 13:00-18:00、无请假 => 09:00-12:00 为迟到异常时段（3h，不计欠工时），仅 08:00-09:00 欠工时 1h；
    /// 且其他工作日加班只能冲抵 1h 弹性欠工时，不能冲抵 3h 迟到异常。
    /// </summary>
    [Fact]
    public void HrRule1_Example1_Punch13To18_Has3hLateAnomalyAndOnly1hDeficit_OvertimeCannotOffsetAnomaly()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 11, 2),
            LeaveDate = new DateOnly(2026, 11, 4), // 11/2 入职，11/3 和 11/4 应打卡
            MonthlyAllowance = 8400m
        };

        var lateDate = new DateOnly(2026, 11, 3);
        var lateRecord = new DailyAttendance
        {
            WorkDate = lateDate,
            FirstPunch = TimeSpan.FromHours(13),
            LastPunch = TimeSpan.FromHours(18)
        };

        var dayResult = calc.CalculateDay(profile, lateDate, lateRecord, referenceToday: new DateOnly(2026, 11, 5));

        Assert.Equal(TimeSpan.FromHours(4), dayResult.PunchedWorkTime);
        Assert.Equal(TimeSpan.FromHours(4), dayResult.CreditedWorkTime);
        Assert.Equal(TimeSpan.FromHours(3), dayResult.AnomalyDuration); // 09:00-12:00
        Assert.Equal(TimeSpan.FromHours(-1), dayResult.NetDelta);       // 仅 08:00-09:00 欠 1h
        Assert.Equal(AnomalyFlags.Late, dayResult.Anomalies);
        Assert.True(dayResult.HasCoreAnomaly);
        Assert.Equal(0.375m, dayResult.AnomalySalaryDeductionDays);
        Assert.Equal(0.625m, dayResult.BaseSalaryAttendanceDays);

        // 下班推算（当天 13:00 打卡、无请假）：补平非异常 08:00-09:00 只需到 19:00，而非 22:00
        var rec = calc.RecommendDeparture(
            new DailyAttendance { WorkDate = lateDate, FirstPunch = TimeSpan.FromHours(13) },
            TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromHours(19), rec.ExactEightHourDeparture);
        Assert.Equal(TimeSpan.FromHours(19), rec.SafeEightHourDeparture);
        Assert.Equal(TimeSpan.FromHours(3), rec.TodayLateAnomalyDuration);

        // 次日加班 4h（08:00-22:00 = 12h，盈余 +4h）：仅冲抵 1h 欠工时，3h 迟到异常仍独立扣减 0.375 天
        var records = new Dictionary<DateOnly, DailyAttendance>
        {
            [lateDate] = lateRecord,
            [new DateOnly(2026, 11, 4)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 11, 4),
                FirstPunch = TimeSpan.FromHours(8),
                LastPunch = TimeSpan.FromHours(22)
            }
        };

        var summary = calc.CalculateMonthSummary(profile, 2026, 11, records, referenceToday: new DateOnly(2026, 11, 30));
        Assert.Equal(TimeSpan.FromHours(3), summary.AnomalyDurationSoFar);
        Assert.Equal(TimeSpan.FromHours(3), summary.NetBalanceSoFar); // -1h + 4h = +3h
        Assert.Equal(0m, summary.DeficitDeductionDays);
        Assert.Equal(0.375m, summary.AnomalyDeductionDays);
        Assert.Equal(2.625m, summary.ExpectedAttendanceDays); // 1(入职首日) + 2 - 0.375
    }

    /// <summary>
    /// HR 规则一例 2：
    /// 工作日全天无打卡、无请假 => 当天考勤异常时段为 8h（旷工/缺卡），不统计欠工时（0h），且不摊派到后续工作日。
    /// </summary>
    [Fact]
    public void HrRule1_Example2_AllDayNoPunchNoLeave_Has8hAnomalyAndZeroDeficit()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 11, 2),
            LeaveDate = new DateOnly(2026, 11, 5), // 11/2 入职；11/3 缺卡旷工，11/4、11/5 未来工作日
            MonthlyAllowance = 8400m
        };

        var absentDate = new DateOnly(2026, 11, 3);
        var dayResult = calc.CalculateDay(profile, absentDate, null, referenceToday: new DateOnly(2026, 11, 4));

        Assert.Equal(TimeSpan.Zero, dayResult.CreditedWorkTime);
        Assert.Equal(TimeSpan.FromHours(8), dayResult.AnomalyDuration);
        Assert.Equal(TimeSpan.Zero, dayResult.NetDelta); // 不欠工时
        Assert.Equal(AnomalyFlags.MissingPunch, dayResult.Anomalies);
        Assert.Equal(1.0m, dayResult.AnomalySalaryDeductionDays);
        Assert.Equal(0m, dayResult.BaseSalaryAttendanceDays);

        var summary = calc.CalculateMonthSummary(
            profile,
            2026,
            11,
            new Dictionary<DateOnly, DailyAttendance>(),
            referenceToday: new DateOnly(2026, 11, 4),
            includeTodayInStats: false);

        Assert.Equal(TimeSpan.FromHours(8), summary.AnomalyDurationSoFar);
        Assert.Equal(TimeSpan.Zero, summary.NetBalanceSoFar);
        Assert.Equal(TimeSpan.Zero, summary.OwedWorkTimeSoFar);
        Assert.Equal(2, summary.RemainingWorkdaysCount);
        Assert.Equal(TimeSpan.FromHours(16), summary.RemainingWorkTimeToFullAttendance);
        Assert.Equal(TimeSpan.FromHours(8), summary.AverageDailyWorkTimeNeeded);
        Assert.Equal(1.0m, summary.AnomalyDeductionDays);
        Assert.Equal(3.0m, summary.ExpectedAttendanceDays); // 1(入职首日) + 3 应打卡日 - 1 旷工异常日
    }

    /// <summary>
    /// HR 规则四：
    /// 仅按核心时段请假 09:00-17:30（7h）且未打卡 => 不报缺卡异常，无异常时段，仅 08:00-09:00 计入 1h 欠工时；
    /// 若手填 08:00-17:30（8h）覆盖满勤且未打卡 => 既不报缺卡也不标 PartialLeave。
    /// </summary>
    [Fact]
    public void HrRule4_CoreOnlyLeave09To1730WithoutPunch_NoMissingPunchAnd1hDeficit()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile { HireDate = new DateOnly(2026, 11, 1) };
        var date = new DateOnly(2026, 11, 10);

        var coreOnlyRecord = new DailyAttendance
        {
            WorkDate = date,
            LeaveSegments =
            [
                new LeaveSegment
                {
                    WorkDate = date,
                    StartOffset = TimeSpan.FromHours(9),
                    EndOffset = new TimeSpan(17, 30, 0)
                }
            ]
        };

        var coreOnlyResult = calc.CalculateDay(profile, date, coreOnlyRecord, referenceToday: new DateOnly(2026, 11, 11));
        Assert.Equal(TimeSpan.FromHours(1), coreOnlyResult.RequiredWorkTime);
        Assert.Equal(TimeSpan.FromHours(7), coreOnlyResult.LeaveCreditedTime);
        Assert.Equal(TimeSpan.Zero, coreOnlyResult.CreditedWorkTime);
        Assert.Equal(TimeSpan.Zero, coreOnlyResult.AnomalyDuration);
        Assert.Equal(TimeSpan.FromHours(-1), coreOnlyResult.NetDelta); // 08:00-09:00 欠 1h
        Assert.Equal(AnomalyFlags.PartialLeave, coreOnlyResult.Anomalies); // 不报 MissingPunch
        Assert.False(coreOnlyResult.HasCoreAnomaly);
        Assert.True(coreOnlyResult.IsOnlyPartialLeaveReminder);

        var fullManualRecord = new DailyAttendance
        {
            WorkDate = date,
            LeaveSegments =
            [
                new LeaveSegment
                {
                    WorkDate = date,
                    StartOffset = TimeSpan.FromHours(8),
                    EndOffset = new TimeSpan(17, 30, 0)
                }
            ]
        };

        var fullManualResult = calc.CalculateDay(profile, date, fullManualRecord, referenceToday: new DateOnly(2026, 11, 11));
        Assert.Equal(TimeSpan.Zero, fullManualResult.RequiredWorkTime);
        Assert.Equal(TimeSpan.FromHours(8), fullManualResult.LeaveCreditedTime);
        Assert.Equal(TimeSpan.Zero, fullManualResult.CreditedWorkTime);
        Assert.Equal(TimeSpan.Zero, fullManualResult.NetDelta);
        Assert.Equal(AnomalyFlags.None, fullManualResult.Anomalies);
    }

    /// <summary>
    /// 未来预设全天请假与全核心请假：
    /// 不提前计入“已累计工时”，且不计入“剩余待打卡工作日”，仅将未覆盖的 08:00-09:00 1h 均摊到其他工作日。
    /// </summary>
    [Fact]
    public void FutureScheduledLeaves_DoNotInflateCreditedSoFarOrRemainingWorkdays()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 11, 2),
            LeaveDate = new DateOnly(2026, 11, 6) // 11/2 入职；应打卡：11/3, 11/4, 11/5, 11/6 (4 天 = 32h)
        };

        var records = new Dictionary<DateOnly, DailyAttendance>
        {
            // 11/5 预设全天请假（未来）
            [new DateOnly(2026, 11, 5)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 11, 5),
                IsFullDayLeave = true
            },
            // 11/6 预设核心时段请假 09:00-17:30（7h，未来，留 1h 欠工时需由 11/3、11/4 均摊）
            [new DateOnly(2026, 11, 6)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 11, 6),
                LeaveSegments =
                [
                    new LeaveSegment
                    {
                        WorkDate = new DateOnly(2026, 11, 6),
                        StartOffset = TimeSpan.FromHours(9),
                        EndOffset = new TimeSpan(17, 30, 0)
                    }
                ]
            }
        };

        var summary = calc.CalculateMonthSummary(
            profile,
            2026,
            11,
            records,
            referenceToday: new DateOnly(2026, 11, 3),
            includeTodayInStats: false);

        // 11/2 入职首日由公司统一维护 8h 外出公干；未来请假不提前计入已累计工时
        Assert.Equal(TimeSpan.FromHours(8), summary.CreditedWorkTimeSoFar);
        Assert.Equal(2, summary.RemainingWorkdaysCount);            // 仅 11/3、11/4 需打卡
        Assert.Equal(TimeSpan.FromHours(17), summary.RemainingWorkTimeToFullAttendance); // 40h - 8h(入职公干) - 8h - 7h = 17h
        Assert.Equal(new TimeSpan(8, 30, 0), summary.AverageDailyWorkTimeNeeded);        // 17h / 2 = 8.5h
    }

    /// <summary>
    /// 跨月周（2026-11-30 周一 ～ 2026-12-06 周日）按自然月截断分别计算，不跨月合并盈亏。
    /// </summary>
    [Fact]
    public void CrossMonthWeek_TruncatesAndCalculatesEachMonthIndependently()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile { HireDate = new DateOnly(2026, 10, 1) };

        var records = new Dictionary<DateOnly, DailyAttendance>
        {
            // 11/30 (周一)：09:00-17:30 => 7h（11 月欠 1h）
            [new DateOnly(2026, 11, 30)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 11, 30),
                FirstPunch = TimeSpan.FromHours(9),
                LastPunch = new TimeSpan(17, 30, 0)
            },
            // 12/01 (周二)：08:00-19:00 => 9h（12 月余 1h，不能冲抵 11 月欠工时）
            [new DateOnly(2026, 12, 1)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 12, 1),
                FirstPunch = TimeSpan.FromHours(8),
                LastPunch = TimeSpan.FromHours(19)
            }
        };

        var referenceToday = new DateOnly(2026, 12, 2);
        var segments = calc.CalculateWeekSummarySegments(profile, new DateOnly(2026, 11, 30), records, referenceToday);

        Assert.Equal(2, segments.Count);

        var novSeg = segments[0];
        Assert.True(novSeg.IsCrossMonthTruncated);
        Assert.Equal(new DateOnly(2026, 11, 30), novSeg.StartDate);
        Assert.Equal(new DateOnly(2026, 11, 30), novSeg.EndDate);
        Assert.Equal(TimeSpan.FromHours(-1), novSeg.NetBalanceSoFar);

        var decSeg = segments[1];
        Assert.True(decSeg.IsCrossMonthTruncated);
        Assert.Equal(new DateOnly(2026, 12, 1), decSeg.StartDate);
        Assert.Equal(new DateOnly(2026, 12, 6), decSeg.EndDate);
        Assert.Equal(TimeSpan.FromHours(1), decSeg.NetBalanceSoFar);

        // CalculateWeekSummary 按 anchorDate 所在月份返回截断后的对应分段
        var novOnly = calc.CalculateWeekSummary(profile, new DateOnly(2026, 11, 30), records, referenceToday);
        var decOnly = calc.CalculateWeekSummary(profile, new DateOnly(2026, 12, 2), records, referenceToday);
        Assert.Equal(TimeSpan.FromHours(-1), novOnly.NetBalanceSoFar);
        Assert.Equal(TimeSpan.FromHours(1), decOnly.NetBalanceSoFar);
    }

    /// <summary>
    /// v2 迟到宽限期：09:01:59 及之前打卡不计迟到异常，且延迟的 1 分 59 秒不计入欠工时（仅欠 08:00-09:00 弹性 1h）。
    /// </summary>
    [Fact]
    public void LateGracePeriod_UpTo090159_IsNotLateAndWaivesGraceMinutes()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile { HireDate = new DateOnly(2026, 11, 1) };
        var date = new DateOnly(2026, 11, 5);

        var record = new DailyAttendance
        {
            WorkDate = date,
            FirstPunch = new TimeSpan(9, 1, 59),
            LastPunch = new TimeSpan(17, 30, 0)
        };

        var result = calc.CalculateDay(profile, date, record, referenceToday: new DateOnly(2026, 11, 6));

        Assert.Equal(AnomalyFlags.None, result.Anomalies);
        Assert.Equal(TimeSpan.Zero, result.AnomalyDuration);
        Assert.Equal(TimeSpan.FromHours(7), result.CreditedWorkTime);
        Assert.Equal(TimeSpan.FromHours(-1), result.NetDelta); // 仅欠 08:00-09:00 的 1h
        Assert.Equal(0m, result.AnomalySalaryDeductionDays);
        Assert.Equal(1.0m, result.BaseSalaryAttendanceDays);

        // 下班推算：09:01:59 打卡免扣宽限 1m59s，补齐 1h 欠工时只需到 19:00:00
        var rec = calc.RecommendDeparture(
            new DailyAttendance { WorkDate = date, FirstPunch = new TimeSpan(9, 1, 59) },
            TimeSpan.Zero,
            profile.RuleConfig);
        Assert.Equal(TimeSpan.Zero, rec.TodayLateAnomalyDuration);
        Assert.Equal(TimeSpan.FromHours(19), rec.ExactEightHourDeparture);
        Assert.Equal(TimeSpan.FromHours(19), rec.SafeEightHourDeparture);
    }

    /// <summary>
    /// v2 迟到宽限失效：09:02:00 及之后打卡，宽限失效，从 09:00:00 开始计考勤异常。
    /// </summary>
    [Fact]
    public void LateGracePeriod_At090200_ExpiresAndCountsAnomalyFrom0900()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile { HireDate = new DateOnly(2026, 11, 1) };
        var date = new DateOnly(2026, 11, 5);

        var record = new DailyAttendance
        {
            WorkDate = date,
            FirstPunch = new TimeSpan(9, 2, 0),
            LastPunch = new TimeSpan(17, 30, 0)
        };

        var result = calc.CalculateDay(profile, date, record, referenceToday: new DateOnly(2026, 11, 6));

        Assert.Equal(AnomalyFlags.Late, result.Anomalies);
        Assert.Equal(TimeSpan.FromMinutes(2), result.AnomalyDuration); // 从 09:00:00 起算 2 分钟
        Assert.Equal(TimeSpan.FromHours(-1), result.NetDelta);         // 仅 08:00-09:00 欠 1h
        Assert.Equal(120m / 28800m, result.AnomalySalaryDeductionDays);
        Assert.Equal(1.0m - 120m / 28800m, result.BaseSalaryAttendanceDays);
    }

    /// <summary>
    /// v2 外出公干电子流：计入有效打卡时间，覆盖核心时段、不欠工时、不扣薪、不报请假提醒。
    /// </summary>
    [Fact]
    public void BusinessTripSegment_CountsAsWorkedTime_CoversCoreAndNoDeduction()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile { HireDate = new DateOnly(2026, 11, 1) };
        var date = new DateOnly(2026, 11, 10);

        // 场景 1：上午 08:00-12:00 外出公干 + 下午 13:30-17:30 打卡 => 满勤 8h，无扣薪无异常
        var halfDayTrip = new DailyAttendance
        {
            WorkDate = date,
            FirstPunch = new TimeSpan(13, 30, 0),
            LastPunch = new TimeSpan(17, 30, 0),
            LeaveSegments =
            [
                new LeaveSegment
                {
                    WorkDate = date,
                    StartOffset = TimeSpan.FromHours(8),
                    EndOffset = TimeSpan.FromHours(12),
                    Kind = LeaveSegmentKind.BusinessTrip,
                    Note = "客户现场支持"
                }
            ]
        };

        var res1 = calc.CalculateDay(profile, date, halfDayTrip, referenceToday: new DateOnly(2026, 11, 11));
        Assert.Equal(TimeSpan.FromHours(8), res1.PunchedWorkTime);
        Assert.Equal(TimeSpan.Zero, res1.LeaveCreditedTime);
        Assert.Equal(TimeSpan.FromHours(8), res1.CreditedWorkTime);
        Assert.Equal(TimeSpan.Zero, res1.NetDelta);
        Assert.Equal(AnomalyFlags.None, res1.Anomalies);
        Assert.Equal(0m, res1.LeaveSalaryDeductionDays);
        Assert.Equal(0m, res1.AnomalySalaryDeductionDays);
        Assert.Equal(1.0m, res1.BaseSalaryAttendanceDays);

        // 场景 2：全天 08:00-17:30 外出公干（无实际打卡）=> 扣除午休计 8h 有效打卡，不报缺卡、不扣薪
        var fullDayTrip = new DailyAttendance
        {
            WorkDate = date,
            LeaveSegments =
            [
                new LeaveSegment
                {
                    WorkDate = date,
                    StartOffset = TimeSpan.FromHours(8),
                    EndOffset = new TimeSpan(17, 30, 0),
                    Kind = LeaveSegmentKind.BusinessTrip,
                    Note = "全天出差"
                }
            ]
        };

        var res2 = calc.CalculateDay(profile, date, fullDayTrip, referenceToday: new DateOnly(2026, 11, 11));
        Assert.Equal(TimeSpan.FromHours(8), res2.PunchedWorkTime);
        Assert.Equal(TimeSpan.Zero, res2.LeaveCreditedTime);
        Assert.Equal(TimeSpan.FromHours(8), res2.CreditedWorkTime);
        Assert.Equal(TimeSpan.Zero, res2.NetDelta);
        Assert.Equal(AnomalyFlags.None, res2.Anomalies);
        Assert.Equal(1.0m, res2.BaseSalaryAttendanceDays);
    }

    /// <summary>
    /// v2 当日结算时机：当日若无末次打卡时间先不计算当日；一旦有末次打卡即视为今日结束并立即结算。
    /// </summary>
    [Fact]
    public void TodayWithoutLastPunch_IsNotCalculatedYet_AndSettledOnceLastPunchRecorded()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 11, 2),
            LeaveDate = new DateOnly(2026, 11, 4), // 11/2 入职；11/3、11/4 应打卡
            MonthlyAllowance = 8400m
        };
        var today = new DateOnly(2026, 11, 3);

        // 仅打上班卡 09:30（超过宽限期），无末次打卡 => 今日暂不结算，不提前扣薪、不计异常
        var inProgressRecord = new DailyAttendance
        {
            WorkDate = today,
            FirstPunch = new TimeSpan(9, 30, 0),
            LastPunch = null
        };

        var pendingDay = calc.CalculateDay(profile, today, inProgressRecord, referenceToday: today);
        Assert.Equal(TimeSpan.Zero, pendingDay.PunchedWorkTime);
        Assert.Equal(TimeSpan.Zero, pendingDay.CreditedWorkTime);
        Assert.Equal(TimeSpan.Zero, pendingDay.AnomalyDuration);
        Assert.Equal(AnomalyFlags.None, pendingDay.Anomalies);
        Assert.Equal(0m, pendingDay.AnomalySalaryDeductionDays);
        Assert.Equal(1.0m, pendingDay.BaseSalaryAttendanceDays);

        var pendingSummary = calc.CalculateMonthSummary(
            profile,
            2026,
            11,
            new Dictionary<DateOnly, DailyAttendance> { [today] = inProgressRecord },
            referenceToday: today,
            includeTodayInStats: false);
        Assert.Equal(TimeSpan.FromHours(8), pendingSummary.CreditedWorkTimeSoFar); // 仅含 11/2 入职首日 8h 外出公干
        Assert.Equal(TimeSpan.Zero, pendingSummary.AnomalyDurationSoFar);
        Assert.Equal(0m, pendingSummary.AnomalyDeductionDays);
        Assert.Equal(2, pendingSummary.RemainingWorkdaysCount);

        // 补录末次打卡 17:30 => 今日立即结算（即使 includeTodayInStats 为 false）
        var finishedRecord = new DailyAttendance
        {
            WorkDate = today,
            FirstPunch = new TimeSpan(9, 30, 0),
            LastPunch = new TimeSpan(17, 30, 0)
        };

        var finishedSummary = calc.CalculateMonthSummary(
            profile,
            2026,
            11,
            new Dictionary<DateOnly, DailyAttendance> { [today] = finishedRecord },
            referenceToday: today,
            includeTodayInStats: false);
        Assert.Equal(new TimeSpan(14, 30, 0), finishedSummary.CreditedWorkTimeSoFar); // 11/2 入职公干 8h + 11/3 实打 6.5h
        Assert.Equal(TimeSpan.FromMinutes(30), finishedSummary.AnomalyDurationSoFar);
        Assert.Equal(TimeSpan.FromHours(-1), finishedSummary.NetBalanceSoFar);
        Assert.Equal(1, finishedSummary.RemainingWorkdaysCount); // 仅剩 11/4
    }

    /// <summary>
    /// v2 可配置考勤规则：自定义弹性时段、核心时段、休息时段、迟到宽限与日窗口。
    /// </summary>
    [Fact]
    public void CustomRuleConfig_AppliesCustomFlexibleCoreRestAndGrace()
    {
        var calc = CreateCalculator();
        var customRules = new AttendanceRuleConfig
        {
            DayStartOffset = TimeSpan.FromHours(6),
            FlexibleStart = new TimeSpan(8, 30, 0),
            CoreStart = new TimeSpan(9, 30, 0),
            CoreEnd = new TimeSpan(18, 0, 0),
            LateGraceDuration = new TimeSpan(0, 10, 0), // 09:40:00 及以前免迟到
            RestIntervals =
            [
                new TimeInterval(TimeSpan.FromHours(12), new TimeSpan(13, 30, 0))
            ]
        };
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 11, 1),
            RuleConfig = customRules
        };
        var date = new DateOnly(2026, 11, 5);

        Assert.Equal(TimeSpan.FromHours(8), customRules.StandardDailyHours);

        // 09:40:00 打卡在宽限内，18:00:00 下班 => 不迟到，仅欠 08:30-09:30 的 1h
        var withinGrace = new DailyAttendance
        {
            WorkDate = date,
            FirstPunch = new TimeSpan(9, 40, 0),
            LastPunch = new TimeSpan(18, 0, 0)
        };
        var res1 = calc.CalculateDay(profile, date, withinGrace, referenceToday: new DateOnly(2026, 11, 6));
        Assert.Equal(AnomalyFlags.None, res1.Anomalies);
        Assert.Equal(TimeSpan.Zero, res1.AnomalyDuration);
        Assert.Equal(TimeSpan.FromHours(-1), res1.NetDelta);

        // 09:40:01 超过宽限 => 从 09:30:00 起算迟到 10m01s
        var pastGrace = new DailyAttendance
        {
            WorkDate = date,
            FirstPunch = new TimeSpan(9, 40, 1),
            LastPunch = new TimeSpan(18, 0, 0)
        };
        var res2 = calc.CalculateDay(profile, date, pastGrace, referenceToday: new DateOnly(2026, 11, 6));
        Assert.Equal(AnomalyFlags.Late, res2.Anomalies);
        Assert.Equal(new TimeSpan(0, 10, 1), res2.AnomalyDuration);
    }

    /// <summary>
    /// v2 薪酬上限封顶：当月净余工时（加班）不发加班费，预期薪资上限封顶 100%。
    /// </summary>
    [Fact]
    public void OvertimeMonthlySurplus_CapsSalaryAt100Percent()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 10, 1),
            MonthlyAllowance = 9000m,
            HousingSubsidy = 1000m
        };

        var records = new Dictionary<DateOnly, DailyAttendance>();
        var calendar = new HolidayCalendarService();
        for (var day = 1; day <= 30; day++)
        {
            var d = new DateOnly(2026, 11, day);
            if (calendar.GetDayKind(d) == DayKind.Workday)
            {
                records[d] = new DailyAttendance
                {
                    WorkDate = d,
                    FirstPunch = TimeSpan.FromHours(8),
                    LastPunch = TimeSpan.FromHours(20) // 每天 10h，整月多 42h
                };
            }
        }

        var summary = calc.CalculateMonthSummary(profile, 2026, 11, records, referenceToday: new DateOnly(2026, 12, 1));
        Assert.True(summary.NetBalanceSoFar > TimeSpan.Zero);
        Assert.Equal(summary.PayDays, summary.ExpectedAttendanceDays);
        Assert.Equal(10000.00m, summary.ExpectedPreTaxPay);
    }

    /// <summary>
    /// 全天请假（计 8h，含弹性时段）：直接扣减当日应出勤上限至 0，不计入欠工时，也不能被当月其他日期加班补回；
    /// 仅请核心时段 09:00-17:30（未请到弹性 1h）：弹性 1h 留在应出勤工时内，可被当月其他日期多余工时补齐。
    /// </summary>
    [Fact]
    public void FullDayLeave_AndFlexibleHourRule_ReducesAttendanceCapAndCannotBeOffsetByOvertime()
    {
        var calc = CreateCalculator();
        var profile = new InternProfile
        {
            HireDate = new DateOnly(2026, 11, 2),
            LeaveDate = new DateOnly(2026, 11, 5), // 11/2 入职(1d)，11/3、11/4、11/5 应打卡(3d)
            MonthlyAllowance = 8400m
        };

        var records = new Dictionary<DateOnly, DailyAttendance>
        {
            // 11/3：全天请假（扣减 8h 应出勤上限，计入 0h，不欠工时，也补不了）
            [new DateOnly(2026, 11, 3)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 11, 3),
                IsFullDayLeave = true
            },
            // 11/4：仅请核心时段 09:00-17:30（7h，未请到弹性 1h，应出勤 1h，欠 1h，可由其他日期多余工时补）
            [new DateOnly(2026, 11, 4)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 11, 4),
                LeaveSegments =
                [
                    new LeaveSegment
                    {
                        WorkDate = new DateOnly(2026, 11, 4),
                        StartOffset = TimeSpan.FromHours(9),
                        EndOffset = new TimeSpan(17, 30, 0)
                    }
                ]
            },
            // 11/5：打卡 08:00-22:00（12h，多出 4h；只能补 11/4 未请到的弹性 1h，不能补 11/3 全天请假或 11/4 的 7h 请假）
            [new DateOnly(2026, 11, 5)] = new DailyAttendance
            {
                WorkDate = new DateOnly(2026, 11, 5),
                FirstPunch = TimeSpan.FromHours(8),
                LastPunch = TimeSpan.FromHours(22)
            }
        };

        var fullLeaveDay = calc.CalculateDay(profile, new DateOnly(2026, 11, 3), records[new DateOnly(2026, 11, 3)], new DateOnly(2026, 11, 10));
        Assert.Equal(TimeSpan.Zero, fullLeaveDay.RequiredWorkTime);
        Assert.Equal(TimeSpan.Zero, fullLeaveDay.CreditedWorkTime);
        Assert.Equal(TimeSpan.FromHours(8), fullLeaveDay.LeaveCreditedTime);
        Assert.Equal(TimeSpan.Zero, fullLeaveDay.NetDelta);
        Assert.Equal(1.0m, fullLeaveDay.LeaveSalaryDeductionDays);
        Assert.Equal(0m, fullLeaveDay.BaseSalaryAttendanceDays);

        var summary = calc.CalculateMonthSummary(profile, 2026, 11, records, referenceToday: new DateOnly(2026, 11, 10));
        // 总应出勤目标 = 8h(11/2入职) + 0h(11/3全天假) + 1h(11/4未请到的弹性1h) + 8h(11/5) = 17h
        Assert.Equal(TimeSpan.FromHours(17), summary.TargetWorkTime);
        // 已计入有效工时 = 8h(11/2入职) + 0h(11/3) + 0h(11/4) + 12h(11/5) = 20h
        Assert.Equal(TimeSpan.FromHours(20), summary.CreditedWorkTimeSoFar);
        // 净盈亏 = 0(11/3) - 1h(11/4) + 4h(11/5) = +3h（11/4 的 1h 已被补齐）
        Assert.Equal(TimeSpan.FromHours(3), summary.NetBalanceSoFar);
        Assert.Equal(0m, summary.DeficitDeductionDays);
        Assert.Equal(1.875m, summary.LeaveDeductionDays); // 1.0 + 0.875
        // 实际出勤上限 = 1(入职) + 3(应打卡工作日) - 1.875(请假) = 2.125 天（加班无法突破请假扣减后的上限）
        Assert.Equal(2.125m, summary.ExpectedAttendanceDays);
    }
}
