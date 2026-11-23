using WorkTime.Models;

namespace WorkTime.Services;

/// <summary>
/// 华为实习生考勤与薪资核心计算引擎（无 UI 依赖，精确到秒）。
/// </summary>
public sealed class AttendanceCalculator
{
    private readonly HolidayCalendarService _calendar;

    public AttendanceCalculator(HolidayCalendarService calendar)
    {
        _calendar = calendar;
    }

    /// <summary>
    /// 计算单日考勤与薪资基础贡献。
    /// </summary>
    public DailyCalculationResult CalculateDay(
        InternProfile profile,
        DateOnly date,
        DailyAttendance? record,
        DateOnly referenceToday,
        bool treatTodayAsFinalized = false)
    {
        var (dayKind, holidayName) = _calendar.ResolveDay(date);
        var isBeforeHire = date < profile.HireDate;
        var isAfterLeave = profile.LeaveDate.HasValue && date > profile.LeaveDate.Value;
        var isOnboardingDay = date == profile.HireDate && !isAfterLeave;

        // 入职前或离职后：不计工时、不计实际出勤天数
        if (isBeforeHire || isAfterLeave)
        {
            return new DailyCalculationResult
            {
                Date = date,
                DayKind = dayKind,
                HolidayName = holidayName,
                IsBeforeHire = isBeforeHire,
                IsAfterLeave = isAfterLeave,
                FirstPunch = record?.FirstPunch,
                LastPunch = record?.LastPunch,
                LeaveSegments = record?.LeaveSegments ?? [],
                RequiredWorkTime = TimeSpan.Zero,
                PunchedWorkTime = TimeSpan.Zero,
                LeaveCreditedTime = TimeSpan.Zero,
                CreditedWorkTime = TimeSpan.Zero,
                Anomalies = AnomalyFlags.None,
                AnomalyResolved = record?.AnomalyResolved ?? false,
                LeaveSalaryDeductionDays = 0m,
                BaseSalaryAttendanceDays = 0m
            };
        }

        // 入职首日：免打卡，不计工时，不计津贴（不算实际出勤天数）
        if (isOnboardingDay)
        {
            return new DailyCalculationResult
            {
                Date = date,
                DayKind = dayKind,
                HolidayName = string.IsNullOrWhiteSpace(holidayName) || holidayName == "工作日" ? "入职首日" : holidayName,
                IsOnboardingDay = true,
                FirstPunch = record?.FirstPunch,
                LastPunch = record?.LastPunch,
                LeaveSegments = record?.LeaveSegments ?? [],
                RequiredWorkTime = TimeSpan.Zero,
                PunchedWorkTime = TimeSpan.Zero,
                LeaveCreditedTime = TimeSpan.Zero,
                CreditedWorkTime = TimeSpan.Zero,
                Anomalies = AnomalyFlags.None,
                AnomalyResolved = true,
                LeaveSalaryDeductionDays = 0m,
                BaseSalaryAttendanceDays = 0m
            };
        }

        // 双休日（含普通周末与调休连休）：不打卡、不计工时、不计薪
        if (dayKind == DayKind.Weekend)
        {
            return new DailyCalculationResult
            {
                Date = date,
                DayKind = dayKind,
                HolidayName = holidayName,
                FirstPunch = record?.FirstPunch,
                LastPunch = record?.LastPunch,
                LeaveSegments = record?.LeaveSegments ?? [],
                RequiredWorkTime = TimeSpan.Zero,
                PunchedWorkTime = TimeSpan.Zero,
                LeaveCreditedTime = TimeSpan.Zero,
                CreditedWorkTime = TimeSpan.Zero,
                Anomalies = AnomalyFlags.None,
                AnomalyResolved = record?.AnomalyResolved ?? false,
                LeaveSalaryDeductionDays = 0m,
                BaseSalaryAttendanceDays = 0m
            };
        }

        // 法定节假日（仅三倍工资法定日，在职期间）：不打卡、打卡不计工时、自动计入 1.0 实际出勤天数
        if (dayKind == DayKind.StatutoryHoliday)
        {
            return new DailyCalculationResult
            {
                Date = date,
                DayKind = dayKind,
                HolidayName = holidayName,
                FirstPunch = record?.FirstPunch,
                LastPunch = record?.LastPunch,
                LeaveSegments = record?.LeaveSegments ?? [],
                RequiredWorkTime = TimeSpan.Zero,
                PunchedWorkTime = TimeSpan.Zero,
                LeaveCreditedTime = TimeSpan.Zero,
                CreditedWorkTime = TimeSpan.Zero,
                Anomalies = AnomalyFlags.None,
                AnomalyResolved = record?.AnomalyResolved ?? false,
                LeaveSalaryDeductionDays = 0m,
                BaseSalaryAttendanceDays = 1.0m
            };
        }

        // 正常在职工作日
        var isFullDayLeave = record?.IsFullDayLeave ?? false;
        var leaveSegments = record?.LeaveSegments ?? [];
        var firstPunch = record?.FirstPunch;
        var lastPunch = record?.LastPunch;

        if (isFullDayLeave)
        {
            // 全天请假：考勤工时计满勤 8h（不欠工时），薪资不计出勤天数（扣 1.0 天）
            return new DailyCalculationResult
            {
                Date = date,
                DayKind = dayKind,
                HolidayName = holidayName,
                IsFullDayLeave = true,
                FirstPunch = firstPunch,
                LastPunch = lastPunch,
                LeaveSegments = leaveSegments,
                RequiredWorkTime = IntervalMath.StandardDailyHours,
                PunchedWorkTime = TimeSpan.Zero,
                LeaveCreditedTime = IntervalMath.StandardDailyHours,
                CreditedWorkTime = IntervalMath.StandardDailyHours,
                Anomalies = AnomalyFlags.None,
                AnomalyResolved = record?.AnomalyResolved ?? false,
                LeaveSalaryDeductionDays = 1.0m,
                BaseSalaryAttendanceDays = 0m
            };
        }

        // 计算有效打卡区间 W = [FirstPunch, LastPunch) \ Rest
        var workedIntervals = new List<TimeInterval>();
        if (firstPunch.HasValue && lastPunch.HasValue && lastPunch.Value > firstPunch.Value)
        {
            var rawPunch = new TimeInterval(firstPunch.Value, lastPunch.Value);
            workedIntervals = IntervalMath.Subtract([rawPunch], IntervalMath.RestIntervals);
        }

        // 计算有效请假区间 L = Leave ∩ Standard8h
        var rawLeaveIntervals = leaveSegments.Select(s => s.ToInterval());
        var creditedLeaveIntervals = IntervalMath.Intersect(rawLeaveIntervals, IntervalMath.StandardWorkIntervals);

        var punchedWorkTime = IntervalMath.TotalDuration(workedIntervals);
        var leaveCreditedTime = IntervalMath.TotalDuration(creditedLeaveIntervals);
        var creditedWorkTime = IntervalMath.TotalDuration(IntervalMath.Union(workedIntervals, creditedLeaveIntervals));

        var leaveDeductionDays = (decimal)leaveCreditedTime.TotalSeconds / (decimal)IntervalMath.StandardDailyHours.TotalSeconds;
        var baseSalaryDays = Math.Max(0m, 1.0m - leaveDeductionDays);

        // 考勤异常检测
        var isFinalized = date < referenceToday || (date == referenceToday && (treatTodayAsFinalized || lastPunch.HasValue));
        var isTodayInProgress = date == referenceToday && !isFinalized;
        var anomalies = DetectAnomalies(
            firstPunch,
            lastPunch,
            creditedLeaveIntervals,
            leaveCreditedTime,
            isFinalized,
            isTodayInProgress);

        return new DailyCalculationResult
        {
            Date = date,
            DayKind = dayKind,
            HolidayName = holidayName,
            FirstPunch = firstPunch,
            LastPunch = lastPunch,
            LeaveSegments = leaveSegments,
            RequiredWorkTime = IntervalMath.StandardDailyHours,
            PunchedWorkTime = punchedWorkTime,
            LeaveCreditedTime = leaveCreditedTime,
            CreditedWorkTime = creditedWorkTime,
            Anomalies = anomalies,
            AnomalyResolved = record?.AnomalyResolved ?? false,
            LeaveSalaryDeductionDays = leaveDeductionDays,
            BaseSalaryAttendanceDays = baseSalaryDays
        };
    }

    /// <summary>
    /// 根据今日上班打卡时间、请假时段和截至昨日净盈亏，推算今日建议下班时间。
    /// </summary>
    public DepartureRecommendation RecommendDeparture(
        DailyAttendance? todayRecord,
        TimeSpan netBalanceBeforeToday)
    {
        if (todayRecord is null || todayRecord.IsFullDayLeave || !todayRecord.FirstPunch.HasValue)
        {
            return new DepartureRecommendation();
        }

        var creditedLeave = IntervalMath.Intersect(
            todayRecord.LeaveSegments.Select(s => s.ToInterval()),
            IntervalMath.StandardWorkIntervals);

        // 计算未被请假覆盖的最晚核心工时结束点（默认 17:30，若下午整段请假则为 12:00）
        var uncoveredCore = IntervalMath.Subtract(IntervalMath.CoreWorkIntervals, creditedLeave);
        TimeSpan? latestCoreEnd = uncoveredCore.Count > 0 ? uncoveredCore[^1].End : null;

        var exactEightHour = IntervalMath.FindDepartureTime(
            todayRecord.FirstPunch.Value,
            creditedLeave,
            IntervalMath.StandardDailyHours);

        TimeSpan? safeEightHour = exactEightHour;
        var needsCoreWait = false;
        if (exactEightHour.HasValue && latestCoreEnd.HasValue && exactEightHour.Value < latestCoreEnd.Value)
        {
            safeEightHour = latestCoreEnd.Value;
            needsCoreWait = true;
        }

        // 补平截至昨日欠工时（或抵扣昨日余工时）所需的今日目标工时
        var catchUpTarget = IntervalMath.StandardDailyHours - netBalanceBeforeToday;
        if (catchUpTarget < TimeSpan.Zero)
        {
            catchUpTarget = TimeSpan.Zero;
        }

        var exactCatchUp = IntervalMath.FindDepartureTime(
            todayRecord.FirstPunch.Value,
            creditedLeave,
            catchUpTarget);

        TimeSpan? safeCatchUp = exactCatchUp;
        if (exactCatchUp.HasValue && latestCoreEnd.HasValue && exactCatchUp.Value < latestCoreEnd.Value)
        {
            safeCatchUp = latestCoreEnd.Value;
        }

        return new DepartureRecommendation
        {
            ExactEightHourDeparture = exactEightHour,
            SafeEightHourDeparture = safeEightHour,
            EarlyArrivalNeedsCoreHourWait = needsCoreWait,
            ExactCatchUpDeparture = exactCatchUp,
            SafeCatchUpDeparture = safeCatchUp
        };
    }

    /// <summary>
    /// 计算整月考勤与预期报酬汇总（结算周期：当月 1 日至月末）。
    /// </summary>
    public PeriodSummary CalculateMonthSummary(
        InternProfile profile,
        int year,
        int month,
        IReadOnlyDictionary<DateOnly, DailyAttendance> records,
        DateOnly referenceToday,
        bool includeTodayInStats = false)
    {
        var startDate = new DateOnly(year, month, 1);
        var endDate = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        return CalculateRangeSummary(
            profile,
            startDate,
            endDate,
            records,
            referenceToday,
            includeTodayInStats,
            overrideMonthPayDays: null);
    }

    /// <summary>
    /// 计算某一周（周一至周日）的考勤明细与当周工时汇总；报酬按参考日期所在月份的计薪天折算。
    /// </summary>
    public PeriodSummary CalculateWeekSummary(
        InternProfile profile,
        DateOnly anyDateInWeek,
        IReadOnlyDictionary<DateOnly, DailyAttendance> records,
        DateOnly referenceToday,
        bool includeTodayInStats = false)
    {
        var daysSinceMonday = ((int)anyDateInWeek.DayOfWeek + 6) % 7;
        var monday = anyDateInWeek.AddDays(-daysSinceMonday);
        var sunday = monday.AddDays(6);

        var monthPayDays = CountMonthPayDays(anyDateInWeek.Year, anyDateInWeek.Month);
        return CalculateRangeSummary(
            profile,
            monday,
            sunday,
            records,
            referenceToday,
            includeTodayInStats,
            overrideMonthPayDays: monthPayDays);
    }

    public int CountMonthPayDays(int year, int month)
    {
        var daysInMonth = DateTime.DaysInMonth(year, month);
        var count = 0;
        for (var day = 1; day <= daysInMonth; day++)
        {
            var kind = _calendar.GetDayKind(new DateOnly(year, month, day));
            if (kind is DayKind.Workday or DayKind.StatutoryHoliday)
            {
                count++;
            }
        }

        return count;
    }

    private PeriodSummary CalculateRangeSummary(
        InternProfile profile,
        DateOnly startDate,
        DateOnly endDate,
        IReadOnlyDictionary<DateOnly, DailyAttendance> records,
        DateOnly referenceToday,
        bool includeTodayInStats,
        int? overrideMonthPayDays)
    {
        var days = new List<DailyCalculationResult>();
        var payDaysInRange = 0;
        var activeWorkdays = 0;
        var activeStatutoryHolidays = 0;

        var targetSeconds = 0L;
        var creditedSoFarSeconds = 0L;
        var netBalanceSoFarSeconds = 0L;
        var remainingWorkdaysCount = 0;
        var remainingFutureLeaveSeconds = 0L;

        var leaveDeductionDays = 0m;
        var baseSalaryAttendanceDays = 0m;
        var pendingAnomalyCount = 0;

        for (var d = startDate; d <= endDate; d = d.AddDays(1))
        {
            records.TryGetValue(d, out var record);
            var dayResult = CalculateDay(profile, d, record, referenceToday, treatTodayAsFinalized: includeTodayInStats);
            days.Add(dayResult);

            if (dayResult.DayKind is DayKind.Workday or DayKind.StatutoryHoliday)
            {
                payDaysInRange++;
            }

            if (!dayResult.IsActive || dayResult.IsOnboardingDay)
            {
                continue;
            }

            if (dayResult.DayKind == DayKind.StatutoryHoliday)
            {
                activeStatutoryHolidays++;
                baseSalaryAttendanceDays += 1.0m;
                continue;
            }

            if (dayResult.DayKind != DayKind.Workday)
            {
                continue;
            }

            activeWorkdays++;
            targetSeconds += (long)dayResult.RequiredWorkTime.TotalSeconds;
            leaveDeductionDays += dayResult.LeaveSalaryDeductionDays;
            baseSalaryAttendanceDays += dayResult.BaseSalaryAttendanceDays;

            if (dayResult.HasPendingAnomaly)
            {
                pendingAnomalyCount++;
            }

            var isCountedAsPast = d < referenceToday || (d == referenceToday && includeTodayInStats);
            if (isCountedAsPast)
            {
                creditedSoFarSeconds += (long)dayResult.CreditedWorkTime.TotalSeconds;
                netBalanceSoFarSeconds += (long)dayResult.NetDelta.TotalSeconds;
            }
            else
            {
                // 今天（未计入统计时）与未来工作日：
                // 若已预先设为全天请假，则计入满勤 8h，无需再打卡均摊
                if (dayResult.IsFullDayLeave)
                {
                    creditedSoFarSeconds += (long)IntervalMath.StandardDailyHours.TotalSeconds;
                }
                else
                {
                    remainingWorkdaysCount++;
                    // 若未来某天已有部分请假，这部分工时已由请假覆盖（不需补班）
                    remainingFutureLeaveSeconds += (long)dayResult.LeaveCreditedTime.TotalSeconds;
                }
            }
        }

        // 距离满勤还差多少打卡工时 = 总目标 - 已累计计入工时 - 未来已请假覆盖工时
        var remainingSeconds = Math.Max(0L, targetSeconds - creditedSoFarSeconds - remainingFutureLeaveSeconds);
        TimeSpan? averageDaily = remainingWorkdaysCount > 0
            ? TimeSpan.FromSeconds((long)Math.Ceiling((double)remainingSeconds / remainingWorkdaysCount))
            : null;

        // 薪资净欠工时扣减：仅当净盈亏为负时按 欠工时/8h 扣减实际出勤天数
        var deficitSecondsForSalary = netBalanceSoFarSeconds < 0 ? -netBalanceSoFarSeconds : 0L;
        var deficitDeductionDays = (decimal)deficitSecondsForSalary / (decimal)IntervalMath.StandardDailyHours.TotalSeconds;
        var expectedAttendanceDays = Math.Max(0m, baseSalaryAttendanceDays - deficitDeductionDays);

        var effectivePayDays = overrideMonthPayDays ?? payDaysInRange;
        var expectedPreTaxPay = effectivePayDays > 0
            ? Math.Round(profile.TotalMonthlyBase * expectedAttendanceDays / effectivePayDays, 2, MidpointRounding.AwayFromZero)
            : 0m;
        var estimatedTax = CalculateLaborRemunerationTax(expectedPreTaxPay);
        var estimatedAfterTaxPay = Math.Max(0m, expectedPreTaxPay - estimatedTax);

        return new PeriodSummary
        {
            StartDate = startDate,
            EndDate = endDate,
            ReferenceToday = referenceToday,
            IncludeTodayInStats = includeTodayInStats,
            Days = days,
            PayDays = effectivePayDays,
            ActiveWorkdays = activeWorkdays,
            ActiveStatutoryHolidays = activeStatutoryHolidays,
            TargetWorkTime = TimeSpan.FromSeconds(targetSeconds),
            CreditedWorkTimeSoFar = TimeSpan.FromSeconds(creditedSoFarSeconds),
            NetBalanceSoFar = TimeSpan.FromSeconds(netBalanceSoFarSeconds),
            RemainingWorkTimeToFullAttendance = TimeSpan.FromSeconds(remainingSeconds),
            RemainingWorkdaysCount = remainingWorkdaysCount,
            AverageDailyWorkTimeNeeded = averageDaily,
            LeaveDeductionDays = leaveDeductionDays,
            DeficitDeductionDays = deficitDeductionDays,
            ExpectedAttendanceDays = expectedAttendanceDays,
            MonthlySalaryBase = profile.TotalMonthlyBase,
            ExpectedPreTaxPay = expectedPreTaxPay,
            EstimatedTax = estimatedTax,
            EstimatedAfterTaxPay = estimatedAfterTaxPay,
            PendingAnomalyCount = pendingAnomalyCount
        };
    }

    /// <summary>
    /// 按劳务报酬所得预扣预缴个人所得税规则计算实习生津贴预扣个税：
    /// - 税前收入 ≤ 800 元：免征（0 元）；
    /// - 800 &lt; 税前收入 ≤ 4000 元：减除起征点 800 元后按 20% 征收；
    /// - 税前收入 &gt; 4000 元：减除 20% 费用（应纳税所得额 = 税前收入 × 80%）后按三级超额累进预扣率（20%/30%/40%）计算。
    /// </summary>
    public static decimal CalculateLaborRemunerationTax(decimal preTaxIncome)
    {
        if (preTaxIncome <= 800m)
        {
            return 0m;
        }

        var taxableIncome = preTaxIncome <= 4000m
            ? preTaxIncome - 800m
            : preTaxIncome * 0.80m;

        var rawTax = taxableIncome switch
        {
            <= 20000m => taxableIncome * 0.20m,
            <= 50000m => taxableIncome * 0.30m - 2000m,
            _ => taxableIncome * 0.40m - 7000m
        };

        return Math.Round(rawTax, 2, MidpointRounding.AwayFromZero);
    }

    private static AnomalyFlags DetectAnomalies(
        TimeSpan? firstPunch,
        TimeSpan? lastPunch,
        IReadOnlyList<TimeInterval> creditedLeaveIntervals,
        TimeSpan leaveCreditedTime,
        bool isFinalized,
        bool isTodayInProgress)
    {
        var flags = AnomalyFlags.None;

        if (leaveCreditedTime > TimeSpan.Zero)
        {
            flags |= AnomalyFlags.PartialLeave;
        }

        if (isTodayInProgress)
        {
            // 今日上班中：若已打上班卡且晚于 09:00，立即提示迟到（除非 09:00~上班卡 的核心工时被请假覆盖）
            if (firstPunch.HasValue && firstPunch.Value > IntervalMath.CoreStart)
            {
                var beforePunchCore = IntervalMath.Intersect(
                    IntervalMath.CoreWorkIntervals,
                    [new TimeInterval(IntervalMath.CoreStart, firstPunch.Value)]);
                var uncoveredLate = IntervalMath.Subtract(beforePunchCore, creditedLeaveIntervals);
                if (uncoveredLate.Count > 0)
                {
                    flags |= AnomalyFlags.Late;
                }
            }

            return flags;
        }

        if (!isFinalized)
        {
            // 未来日期：仅若已预先设置部分请假时保留 PartialLeave，不报缺卡
            return flags;
        }

        // 已完结工作日（过去日期，或今日已打下班卡/手动计入今日）
        if (!firstPunch.HasValue || !lastPunch.HasValue || lastPunch.Value <= firstPunch.Value)
        {
            flags |= AnomalyFlags.MissingPunch;
            return flags;
        }

        if (firstPunch.Value > IntervalMath.CoreStart)
        {
            var beforePunchCore = IntervalMath.Intersect(
                IntervalMath.CoreWorkIntervals,
                [new TimeInterval(IntervalMath.CoreStart, firstPunch.Value)]);
            var uncoveredLate = IntervalMath.Subtract(beforePunchCore, creditedLeaveIntervals);
            if (uncoveredLate.Count > 0)
            {
                flags |= AnomalyFlags.Late;
            }
        }

        if (lastPunch.Value < IntervalMath.CoreEnd)
        {
            var afterPunchCore = IntervalMath.Intersect(
                IntervalMath.CoreWorkIntervals,
                [new TimeInterval(lastPunch.Value, IntervalMath.CoreEnd)]);
            var uncoveredEarly = IntervalMath.Subtract(afterPunchCore, creditedLeaveIntervals);
            if (uncoveredEarly.Count > 0)
            {
                flags |= AnomalyFlags.EarlyLeave;
            }
        }

        return flags;
    }
}
