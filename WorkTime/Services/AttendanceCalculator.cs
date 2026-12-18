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
        var rules = profile.RuleConfig ?? AttendanceRuleConfig.CreateDefault();
        var standardDailyHours = rules.StandardDailyHours;
        var standardWorkIntervals = rules.StandardWorkIntervals;
        var coreWorkIntervals = rules.CoreWorkIntervals;
        var restIntervals = rules.RestIntervals;

        var (dayKind, holidayName) = _calendar.ResolveDay(date);
        var isBeforeHire = date < profile.HireDate;
        var isAfterLeave = profile.LeaveDate.HasValue && date > profile.LeaveDate.Value;
        var isOnboardingDay = date == profile.HireDate && !isAfterLeave;
        var isBeforePayStart = !isBeforeHire && !isAfterLeave && date < profile.EffectivePayStartDate;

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

        // 入职首日：公司统一维护当天工时为“外出公干”（工作日计满勤 8h、免打卡、不欠工时）；
        // 若当日在起薪日及之后且属于计薪日（工作日或法定节假日），计入 1.0 实际出勤天数；起薪日前不计薪。
        if (isOnboardingDay)
        {
            var isWorkday = dayKind == DayKind.Workday;
            var isPayDay = dayKind is DayKind.Workday or DayKind.StatutoryHoliday;
            var onboardingHours = isWorkday ? standardDailyHours : TimeSpan.Zero;
            return new DailyCalculationResult
            {
                Date = date,
                DayKind = dayKind,
                HolidayName = string.IsNullOrWhiteSpace(holidayName) || holidayName == "工作日" ? "入职首日" : holidayName,
                IsOnboardingDay = true,
                IsBeforePayStart = isBeforePayStart,
                FirstPunch = record?.FirstPunch,
                LastPunch = record?.LastPunch,
                LeaveSegments = record?.LeaveSegments ?? [],
                RequiredWorkTime = onboardingHours,
                PunchedWorkTime = onboardingHours,
                LeaveCreditedTime = TimeSpan.Zero,
                CreditedWorkTime = onboardingHours,
                Anomalies = AnomalyFlags.None,
                AnomalyResolved = true,
                LeaveSalaryDeductionDays = 0m,
                BaseSalaryAttendanceDays = (!isBeforePayStart && isPayDay) ? 1.0m : 0m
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
                IsBeforePayStart = isBeforePayStart,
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

        // 法定节假日（仅三倍工资法定日，在职期间）：不打卡、打卡不计工时、起薪日及之后自动计入 1.0 实际出勤天数
        if (dayKind == DayKind.StatutoryHoliday)
        {
            return new DailyCalculationResult
            {
                Date = date,
                DayKind = dayKind,
                HolidayName = holidayName,
                IsBeforePayStart = isBeforePayStart,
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
                BaseSalaryAttendanceDays = isBeforePayStart ? 0m : 1.0m
            };
        }

        // 正常在职工作日
        var isFullDayLeave = record?.IsFullDayLeave ?? false;
        var leaveSegments = record?.LeaveSegments ?? [];
        var firstPunch = record?.FirstPunch;
        var lastPunch = record?.LastPunch;

        if (isFullDayLeave)
        {
            // 全天请假（计 8h，含弹性时段）：直接扣减当日应出勤工时与出勤上限至 0，不计入欠工时，也无法用其他日期工时补回
            return new DailyCalculationResult
            {
                Date = date,
                DayKind = dayKind,
                HolidayName = holidayName,
                IsBeforePayStart = isBeforePayStart,
                IsFullDayLeave = true,
                FirstPunch = firstPunch,
                LastPunch = lastPunch,
                LeaveSegments = leaveSegments,
                RequiredWorkTime = TimeSpan.Zero,
                PunchedWorkTime = TimeSpan.Zero,
                LeaveCreditedTime = standardDailyHours,
                CreditedWorkTime = TimeSpan.Zero,
                Anomalies = AnomalyFlags.None,
                AnomalyResolved = record?.AnomalyResolved ?? false,
                LeaveSalaryDeductionDays = isBeforePayStart ? 0m : 1.0m,
                BaseSalaryAttendanceDays = 0m
            };
        }

        // 计算有效请假区间 L = Leave ∩ StandardWorkIntervals（不含外出公干）
        // 请假了几个小时，就扣减几个小时当日应出勤工时（实际出勤上限）
        var rawLeaveIntervals = leaveSegments
            .Where(s => s.Kind == LeaveSegmentKind.Leave)
            .Select(s => s.ToInterval());
        var creditedLeaveIntervals = IntervalMath.Intersect(rawLeaveIntervals, standardWorkIntervals);
        var leaveCreditedTime = IntervalMath.TotalDuration(creditedLeaveIntervals);
        var requiredWorkTime = standardDailyHours > leaveCreditedTime
            ? standardDailyHours - leaveCreditedTime
            : TimeSpan.Zero;
        var dailySeconds = standardDailyHours > TimeSpan.Zero ? (decimal)standardDailyHours.TotalSeconds : 28800m;
        var leaveDeductionDays = isBeforePayStart ? 0m : (decimal)leaveCreditedTime.TotalSeconds / dailySeconds;

        var isFinalized = date < referenceToday || (date == referenceToday && (treatTodayAsFinalized || lastPunch.HasValue));
        var isTodayPendingLastPunch = date == referenceToday && !isFinalized;

        // v2 规则：当日如果没有末次打卡时间，先不计算当日打卡工时与异常（有末次打卡才结算）；但已设置的请假仍扣减当日应出勤上限
        if (isTodayPendingLastPunch)
        {
            var pendingBaseSalaryDays = isBeforePayStart ? 0m : Math.Max(0m, 1.0m - leaveDeductionDays);
            return new DailyCalculationResult
            {
                Date = date,
                DayKind = dayKind,
                HolidayName = holidayName,
                IsBeforePayStart = isBeforePayStart,
                FirstPunch = firstPunch,
                LastPunch = lastPunch,
                LeaveSegments = leaveSegments,
                RequiredWorkTime = requiredWorkTime,
                PunchedWorkTime = TimeSpan.Zero,
                LeaveCreditedTime = leaveCreditedTime,
                CreditedWorkTime = TimeSpan.Zero,
                AnomalyDuration = TimeSpan.Zero,
                Anomalies = AnomalyFlags.None,
                AnomalyResolved = record?.AnomalyResolved ?? false,
                LeaveSalaryDeductionDays = leaveDeductionDays,
                AnomalySalaryDeductionDays = 0m,
                BaseSalaryAttendanceDays = pendingBaseSalaryDays
            };
        }

        // 计算有效打卡区间与外出公干区间（计入打卡时间）
        var hasValidPunchPair = firstPunch.HasValue && lastPunch.HasValue && lastPunch.Value > firstPunch.Value;
        var rawPunchIntervals = new List<TimeInterval>();
        if (hasValidPunchPair)
        {
            var rawPunch = new TimeInterval(firstPunch!.Value, lastPunch!.Value);
            rawPunchIntervals = IntervalMath.Subtract([rawPunch], restIntervals);
        }

        var businessTripIntervals = IntervalMath.Subtract(
            leaveSegments.Where(s => s.Kind == LeaveSegmentKind.BusinessTrip).Select(s => s.ToInterval()),
            restIntervals);
        var rawWorkedIntervals = IntervalMath.Union(rawPunchIntervals, businessTripIntervals);

        // 剔除与有效请假重叠的打卡时段，避免盘中请假重复计入纯打卡时长
        var workedIntervals = IntervalMath.Subtract(rawWorkedIntervals, creditedLeaveIntervals);

        // v2 规则：早上迟到宽限期（默认 09:01:59 及之前打卡不计迟到，且延迟部分免计欠工时）
        var graceIntervals = new List<TimeInterval>();
        if (hasValidPunchPair &&
            firstPunch!.Value > rules.CoreStart &&
            firstPunch.Value <= rules.LateGraceDeadline)
        {
            var rawGrace = IntervalMath.Intersect(
                coreWorkIntervals,
                [new TimeInterval(rules.CoreStart, firstPunch.Value)]);
            graceIntervals = IntervalMath.Subtract(rawGrace, IntervalMath.Union(workedIntervals, creditedLeaveIntervals));
        }

        // 请假不再计入“计入工时”，而是直接扣减 RequiredWorkTime；异常检测时仍以 打卡 ∪ 请假 ∪ 宽限 判定核心工时覆盖
        var creditedWorkIntervals = IntervalMath.Union(workedIntervals, graceIntervals);
        var coveredIntervals = IntervalMath.Union(creditedWorkIntervals, creditedLeaveIntervals);

        var punchedWorkTime = IntervalMath.TotalDuration(workedIntervals);
        var creditedWorkTime = IntervalMath.TotalDuration(creditedWorkIntervals);

        // 考勤异常检测与异常时段时长计算（按 HR 规则一：异常时段不计入欠工时）
        var hasEffectiveWork = hasValidPunchPair || businessTripIntervals.Count > 0;
        var (anomalies, anomalyDuration) = DetectAnomaliesAndDuration(
            rules,
            firstPunch,
            lastPunch,
            hasValidPunchPair,
            hasEffectiveWork,
            coveredIntervals,
            creditedLeaveIntervals,
            leaveCreditedTime,
            isFinalized);

        var anomalyDeductionDays = isBeforePayStart ? 0m : (decimal)anomalyDuration.TotalSeconds / dailySeconds;
        var baseSalaryDays = isBeforePayStart ? 0m : Math.Max(0m, 1.0m - leaveDeductionDays - anomalyDeductionDays);

        return new DailyCalculationResult
        {
            Date = date,
            DayKind = dayKind,
            HolidayName = holidayName,
            IsBeforePayStart = isBeforePayStart,
            FirstPunch = firstPunch,
            LastPunch = lastPunch,
            LeaveSegments = leaveSegments,
            RequiredWorkTime = requiredWorkTime,
            PunchedWorkTime = punchedWorkTime,
            LeaveCreditedTime = leaveCreditedTime,
            CreditedWorkTime = creditedWorkTime,
            AnomalyDuration = anomalyDuration,
            Anomalies = anomalies,
            AnomalyResolved = record?.AnomalyResolved ?? false,
            LeaveSalaryDeductionDays = leaveDeductionDays,
            AnomalySalaryDeductionDays = anomalyDeductionDays,
            BaseSalaryAttendanceDays = baseSalaryDays
        };
    }

    /// <summary>
    /// 根据今日上班打卡时间、请假/公干时段和截至昨日净盈亏，推算今日建议下班时间。
    /// 若今日在迟到宽限期内，宽限分钟数免扣；超过宽限则按 HR 规则从 CoreStart 起算迟到异常时段。
    /// </summary>
    public DepartureRecommendation RecommendDeparture(
        DailyAttendance? todayRecord,
        TimeSpan netBalanceBeforeToday,
        AttendanceRuleConfig? ruleConfig = null)
    {
        if (todayRecord is null || todayRecord.IsFullDayLeave || !todayRecord.FirstPunch.HasValue)
        {
            return new DepartureRecommendation();
        }

        var rules = ruleConfig ?? AttendanceRuleConfig.CreateDefault();
        var standardDailyHours = rules.StandardDailyHours;
        var standardWorkIntervals = rules.StandardWorkIntervals;
        var coreWorkIntervals = rules.CoreWorkIntervals;
        var restIntervals = rules.RestIntervals;

        var creditedLeave = IntervalMath.Intersect(
            todayRecord.LeaveSegments.Where(s => s.Kind == LeaveSegmentKind.Leave).Select(s => s.ToInterval()),
            standardWorkIntervals);

        var businessTrip = IntervalMath.Subtract(
            todayRecord.LeaveSegments.Where(s => s.Kind == LeaveSegmentKind.BusinessTrip).Select(s => s.ToInterval()),
            restIntervals);

        var preCovered = IntervalMath.Union(creditedLeave, businessTrip);

        // 宽限期内免计欠工时；超过宽限期则宽限失效，从 CoreStart 起算迟到异常时段
        var lateAnomalyIntervals = new List<TimeInterval>();
        var graceIntervals = new List<TimeInterval>();
        if (todayRecord.FirstPunch.Value > rules.CoreStart)
        {
            var beforePunchCore = IntervalMath.Intersect(
                coreWorkIntervals,
                [new TimeInterval(rules.CoreStart, todayRecord.FirstPunch.Value)]);
            var uncoveredBeforePunch = IntervalMath.Subtract(beforePunchCore, preCovered);
            if (todayRecord.FirstPunch.Value <= rules.LateGraceDeadline)
            {
                graceIntervals = uncoveredBeforePunch;
            }
            else
            {
                lateAnomalyIntervals = uncoveredBeforePunch;
            }
        }

        var lateAnomalyDuration = IntervalMath.TotalDuration(lateAnomalyIntervals);
        var nonDeficitCovered = IntervalMath.Union(
            IntervalMath.Union(preCovered, graceIntervals),
            lateAnomalyIntervals);

        // 计算未被请假/公干覆盖的最晚核心工时结束点（默认 17:30，若下午整段请假则为 12:00）
        var uncoveredCore = IntervalMath.Subtract(coreWorkIntervals, preCovered);
        TimeSpan? latestCoreEnd = uncoveredCore.Count > 0 ? uncoveredCore[^1].End : null;

        var exactEightHour = IntervalMath.FindDepartureTime(
            todayRecord.FirstPunch.Value,
            nonDeficitCovered,
            standardDailyHours,
            rules);

        TimeSpan? safeEightHour = exactEightHour;
        var needsCoreWait = false;
        if (exactEightHour.HasValue && latestCoreEnd.HasValue && exactEightHour.Value < latestCoreEnd.Value)
        {
            safeEightHour = latestCoreEnd.Value;
            needsCoreWait = true;
        }

        // 补平截至昨日欠工时（或抵扣昨日余工时）所需的今日目标工时
        var catchUpTarget = standardDailyHours - netBalanceBeforeToday;
        if (catchUpTarget < TimeSpan.Zero)
        {
            catchUpTarget = TimeSpan.Zero;
        }

        var exactCatchUp = IntervalMath.FindDepartureTime(
            todayRecord.FirstPunch.Value,
            nonDeficitCovered,
            catchUpTarget,
            rules);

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
            SafeCatchUpDeparture = safeCatchUp,
            TodayLateAnomalyDuration = lateAnomalyDuration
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
            overrideMonthPayDays: null,
            isCrossMonthTruncated: false);
    }

    /// <summary>
    /// 计算某一周（周一至周日）的考勤明细与当周工时汇总；
    /// 若该周跨月，则按 anyDateInWeek 所属自然月截断（HR 工时不跨月冲抵）。
    /// </summary>
    public PeriodSummary CalculateWeekSummary(
        InternProfile profile,
        DateOnly anyDateInWeek,
        IReadOnlyDictionary<DateOnly, DailyAttendance> records,
        DateOnly referenceToday,
        bool includeTodayInStats = false)
    {
        var segments = CalculateWeekSummarySegments(
            profile,
            anyDateInWeek,
            records,
            referenceToday,
            includeTodayInStats);

        return segments.First(s =>
            s.StartDate.Year == anyDateInWeek.Year && s.StartDate.Month == anyDateInWeek.Month);
    }

    /// <summary>
    /// 计算某一周（周一至周日）按自然月截断后的分段汇总：
    /// 未跨月返回 1 段；跨月时按月末/月初拆分为 2 段分别独立计算，不跨月合并工时盈亏。
    /// </summary>
    public IReadOnlyList<PeriodSummary> CalculateWeekSummarySegments(
        InternProfile profile,
        DateOnly anyDateInWeek,
        IReadOnlyDictionary<DateOnly, DailyAttendance> records,
        DateOnly referenceToday,
        bool includeTodayInStats = false)
    {
        var daysSinceMonday = ((int)anyDateInWeek.DayOfWeek + 6) % 7;
        var monday = anyDateInWeek.AddDays(-daysSinceMonday);
        var sunday = monday.AddDays(6);

        if (monday.Year == sunday.Year && monday.Month == sunday.Month)
        {
            var monthPayDays = CountMonthPayDays(monday.Year, monday.Month);
            return
            [
                CalculateRangeSummary(
                    profile,
                    monday,
                    sunday,
                    records,
                    referenceToday,
                    includeTodayInStats,
                    overrideMonthPayDays: monthPayDays,
                    isCrossMonthTruncated: false)
            ];
        }

        var firstMonthEnd = new DateOnly(monday.Year, monday.Month, DateTime.DaysInMonth(monday.Year, monday.Month));
        var secondMonthStart = firstMonthEnd.AddDays(1);

        var firstSegment = CalculateRangeSummary(
            profile,
            monday,
            firstMonthEnd,
            records,
            referenceToday,
            includeTodayInStats,
            overrideMonthPayDays: CountMonthPayDays(monday.Year, monday.Month),
            isCrossMonthTruncated: true);

        var secondSegment = CalculateRangeSummary(
            profile,
            secondMonthStart,
            sunday,
            records,
            referenceToday,
            includeTodayInStats,
            overrideMonthPayDays: CountMonthPayDays(sunday.Year, sunday.Month),
            isCrossMonthTruncated: true);

        return [firstSegment, secondSegment];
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
        int? overrideMonthPayDays,
        bool isCrossMonthTruncated)
    {
        var rules = profile.RuleConfig ?? AttendanceRuleConfig.CreateDefault();
        var standardDailyHours = rules.StandardDailyHours;
        var standardWorkIntervals = rules.StandardWorkIntervals;
        var coreWorkIntervals = rules.CoreWorkIntervals;
        var dailySeconds = standardDailyHours > TimeSpan.Zero ? (decimal)standardDailyHours.TotalSeconds : 28800m;

        var days = new List<DailyCalculationResult>();
        var payDaysInRange = 0;
        var activeWorkdays = 0;
        var paidActiveWorkdays = 0;
        var activeOnboardingPayDays = 0;
        var activeStatutoryHolidays = 0;

        var targetSeconds = 0L;
        var creditedSoFarSeconds = 0L;
        var anomalySoFarSeconds = 0L;
        var netBalanceSoFarSeconds = 0L;
        var remainingWorkdaysCount = 0;
        var remainingFutureOnboardingSeconds = 0L;
        var remainingFutureAnomalySeconds = 0L;

        var leaveDeductionDays = 0m;
        var anomalyDeductionDays = 0m;
        var baseSalaryAttendanceDays = 0m;
        var pendingAnomalyCount = 0;
        var pendingCoreAnomalyCount = 0;
        var pendingPartialLeaveReminderCount = 0;

        for (var d = startDate; d <= endDate; d = d.AddDays(1))
        {
            records.TryGetValue(d, out var record);
            var dayResult = CalculateDay(profile, d, record, referenceToday, treatTodayAsFinalized: includeTodayInStats);
            days.Add(dayResult);

            if (dayResult.DayKind is DayKind.Workday or DayKind.StatutoryHoliday)
            {
                payDaysInRange++;
            }

            if (!dayResult.IsActive)
            {
                continue;
            }

            if (dayResult.IsOnboardingDay)
            {
                if (dayResult.DayKind == DayKind.Workday)
                {
                    targetSeconds += (long)dayResult.RequiredWorkTime.TotalSeconds;
                    if (d <= referenceToday)
                    {
                        creditedSoFarSeconds += (long)dayResult.CreditedWorkTime.TotalSeconds;
                    }
                    else
                    {
                        remainingFutureOnboardingSeconds += (long)dayResult.CreditedWorkTime.TotalSeconds;
                    }
                }

                if (dayResult.BaseSalaryAttendanceDays > 0m)
                {
                    activeOnboardingPayDays++;
                    baseSalaryAttendanceDays += dayResult.BaseSalaryAttendanceDays;
                }
                continue;
            }

            if (dayResult.DayKind == DayKind.StatutoryHoliday)
            {
                if (!dayResult.IsBeforePayStart)
                {
                    activeStatutoryHolidays++;
                    baseSalaryAttendanceDays += 1.0m;
                }
                continue;
            }

            if (dayResult.DayKind != DayKind.Workday)
            {
                continue;
            }

            activeWorkdays++;
            if (!dayResult.IsBeforePayStart)
            {
                paidActiveWorkdays++;
            }
            targetSeconds += (long)dayResult.RequiredWorkTime.TotalSeconds;
            leaveDeductionDays += dayResult.LeaveSalaryDeductionDays;
            anomalyDeductionDays += dayResult.AnomalySalaryDeductionDays;
            baseSalaryAttendanceDays += dayResult.BaseSalaryAttendanceDays;

            if (dayResult.HasPendingAnomaly)
            {
                pendingAnomalyCount++;
                if (dayResult.HasCoreAnomaly)
                {
                    pendingCoreAnomalyCount++;
                }
                else if (dayResult.IsOnlyPartialLeaveReminder)
                {
                    pendingPartialLeaveReminderCount++;
                }
            }

            var isCountedAsPast = d < referenceToday || (d == referenceToday && (includeTodayInStats || dayResult.LastPunch.HasValue));
            if (isCountedAsPast)
            {
                creditedSoFarSeconds += (long)dayResult.CreditedWorkTime.TotalSeconds;
                anomalySoFarSeconds += (long)dayResult.AnomalyDuration.TotalSeconds;
                netBalanceSoFarSeconds += (long)dayResult.NetDelta.TotalSeconds;
            }
            else
            {
                // 今天（尚未打末次卡时）与未来工作日：
                // 1. 全天请假或手填请假已扣完当日应出勤工时（RequiredWorkTime == 0）：不计入剩余待打卡天数；
                // 2. 仅覆盖全部核心时段（如 09:00-17:30 共 7h）且当日未打卡：当天不需来打卡，未请到的弹性 1h 已留在 RequiredWorkTime 中，均摊到其他工作日。
                var creditedLeaveIntervals = IntervalMath.Intersect(
                    dayResult.LeaveSegments.Where(s => s.Kind == LeaveSegmentKind.Leave).Select(s => s.ToInterval()),
                    standardWorkIntervals);
                var isAllCoreCoveredByLeave = !dayResult.IsFullDayLeave
                    && dayResult.LeaveCreditedTime > TimeSpan.Zero
                    && IntervalMath.Subtract(coreWorkIntervals, creditedLeaveIntervals).Count == 0;
                var isOffAllDayByLeave = dayResult.IsFullDayLeave
                    || dayResult.RequiredWorkTime <= TimeSpan.Zero
                    || (isAllCoreCoveredByLeave && !dayResult.FirstPunch.HasValue);

                if (!isOffAllDayByLeave)
                {
                    remainingWorkdaysCount++;
                    remainingFutureAnomalySeconds += (long)dayResult.AnomalyDuration.TotalSeconds;
                }
            }
        }

        // 距离满勤（0 欠工时）还差多少打卡工时：
        // = 扣除请假后的总应出勤目标 - 已累计有效工时 - 已发生异常时段(不计欠工时) - 未来入职首日公干工时 - 今日已发生迟到异常时段
        var remainingSeconds = Math.Max(
            0L,
            targetSeconds - creditedSoFarSeconds - anomalySoFarSeconds - remainingFutureOnboardingSeconds - remainingFutureAnomalySeconds);
        TimeSpan? averageDaily = remainingWorkdaysCount > 0
            ? TimeSpan.FromSeconds((long)Math.Ceiling((double)remainingSeconds / remainingWorkdaysCount))
            : null;

        // 薪资净欠工时扣减：请假已直接扣减应打卡工作日（实际出勤上限），仅当净盈亏为负时按 欠工时/基准日工时 扣减（异常时段已独立扣减，不会被加班冲抵；加班封顶上限）
        var deficitSecondsForSalary = netBalanceSoFarSeconds < 0 ? -netBalanceSoFarSeconds : 0L;
        var deficitDeductionDays = (decimal)deficitSecondsForSalary / dailySeconds;
        var maxAttendanceDays = Math.Max(0m, paidActiveWorkdays - leaveDeductionDays + activeOnboardingPayDays + activeStatutoryHolidays);
        var expectedAttendanceDays = Math.Min(maxAttendanceDays, Math.Max(0m, baseSalaryAttendanceDays - deficitDeductionDays));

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
            PaidActiveWorkdays = paidActiveWorkdays,
            ActiveOnboardingPayDays = activeOnboardingPayDays,
            ActiveStatutoryHolidays = activeStatutoryHolidays,
            TargetWorkTime = TimeSpan.FromSeconds(targetSeconds),
            CreditedWorkTimeSoFar = TimeSpan.FromSeconds(creditedSoFarSeconds),
            AnomalyDurationSoFar = TimeSpan.FromSeconds(anomalySoFarSeconds),
            NetBalanceSoFar = TimeSpan.FromSeconds(netBalanceSoFarSeconds),
            RemainingWorkTimeToFullAttendance = TimeSpan.FromSeconds(remainingSeconds),
            RemainingWorkdaysCount = remainingWorkdaysCount,
            AverageDailyWorkTimeNeeded = averageDaily,
            LeaveDeductionDays = leaveDeductionDays,
            AnomalyDeductionDays = anomalyDeductionDays,
            DeficitDeductionDays = deficitDeductionDays,
            ExpectedAttendanceDays = expectedAttendanceDays,
            MonthlySalaryBase = profile.TotalMonthlyBase,
            ExpectedPreTaxPay = expectedPreTaxPay,
            EstimatedTax = estimatedTax,
            EstimatedAfterTaxPay = estimatedAfterTaxPay,
            PendingAnomalyCount = pendingAnomalyCount,
            PendingCoreAnomalyCount = pendingCoreAnomalyCount,
            PendingPartialLeaveReminderCount = pendingPartialLeaveReminderCount,
            IsCrossMonthTruncated = isCrossMonthTruncated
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

    private static (AnomalyFlags Flags, TimeSpan AnomalyDuration) DetectAnomaliesAndDuration(
        AttendanceRuleConfig rules,
        TimeSpan? firstPunch,
        TimeSpan? lastPunch,
        bool hasValidPunchPair,
        bool hasEffectiveWork,
        IReadOnlyList<TimeInterval> coveredIntervals,
        IReadOnlyList<TimeInterval> creditedLeaveIntervals,
        TimeSpan leaveCreditedTime,
        bool isFinalized)
    {
        var flags = AnomalyFlags.None;
        var standardDailyHours = rules.StandardDailyHours;
        var coreWorkIntervals = rules.CoreWorkIntervals;

        // 仅非全天请假标记弱化提醒；若请假时段已覆盖满基准工时，等同全天请假，不标 PartialLeave
        if (leaveCreditedTime > TimeSpan.Zero && leaveCreditedTime < standardDailyHours)
        {
            flags |= AnomalyFlags.PartialLeave;
        }

        if (!isFinalized)
        {
            // 未来日期：仅若已预先设置部分请假时保留 PartialLeave，不报缺卡、无异常时段
            return (flags, TimeSpan.Zero);
        }

        // 已完结工作日（过去日期，或今日已打下班卡/手动计入今日）
        if (!hasEffectiveWork)
        {
            // HR 规则一例 2：全天无打卡、无外出公干且无请假，整日基准工时均为考勤异常时段（旷工/缺卡），不计欠工时
            if (leaveCreditedTime == TimeSpan.Zero)
            {
                flags |= AnomalyFlags.MissingPunch;
                return (flags, standardDailyHours);
            }

            // HR 规则四：若请假已完全覆盖全部核心工时（如 09:00-17:30 或 08:00-17:30），无缺卡异常
            var uncoveredCoreWithoutPunch = IntervalMath.Subtract(coreWorkIntervals, creditedLeaveIntervals);
            if (uncoveredCoreWithoutPunch.Count > 0)
            {
                flags |= AnomalyFlags.MissingPunch;
                return (flags, IntervalMath.TotalDuration(uncoveredCoreWithoutPunch));
            }

            return (flags, TimeSpan.Zero);
        }

        // 有打卡记录时检测迟到（超过宽限期才算迟到，且宽限失效从 CoreStart 起算）与早退
        if (hasValidPunchPair)
        {
            if (firstPunch!.Value > rules.LateGraceDeadline)
            {
                var beforePunchCore = IntervalMath.Intersect(
                    coreWorkIntervals,
                    [new TimeInterval(rules.CoreStart, firstPunch.Value)]);
                var uncoveredLate = IntervalMath.Subtract(beforePunchCore, coveredIntervals);
                if (uncoveredLate.Count > 0)
                {
                    flags |= AnomalyFlags.Late;
                }
            }

            if (lastPunch!.Value < rules.CoreEnd)
            {
                var afterPunchCore = IntervalMath.Intersect(
                    coreWorkIntervals,
                    [new TimeInterval(lastPunch.Value, rules.CoreEnd)]);
                var uncoveredEarly = IntervalMath.Subtract(afterPunchCore, coveredIntervals);
                if (uncoveredEarly.Count > 0)
                {
                    flags |= AnomalyFlags.EarlyLeave;
                }
            }
        }

        // 未被打卡、外出公干、请假与宽限覆盖的核心工时即为考勤异常时段（不计入欠工时）
        var uncoveredCore = IntervalMath.Subtract(coreWorkIntervals, coveredIntervals);
        var anomalyDuration = IntervalMath.TotalDuration(uncoveredCore);
        if (!hasValidPunchPair && anomalyDuration > TimeSpan.Zero)
        {
            flags |= AnomalyFlags.MissingPunch;
        }

        return (flags, anomalyDuration);
    }
}
