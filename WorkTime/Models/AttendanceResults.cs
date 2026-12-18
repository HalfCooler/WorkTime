namespace WorkTime.Models;

/// <summary>
/// 单日考勤与薪资计算明细。
/// </summary>
public sealed class DailyCalculationResult
{
    public required DateOnly Date { get; init; }
    public required DayKind DayKind { get; init; }
    public string HolidayName { get; init; } = string.Empty;

    public bool IsBeforeHire { get; init; }
    public bool IsAfterLeave { get; init; }
    public bool IsActive => !IsBeforeHire && !IsAfterLeave;
    public bool IsOnboardingDay { get; init; }

    /// <summary>是否处于“入职之后、起薪日之前”的不计薪区间。</summary>
    public bool IsBeforePayStart { get; init; }

    public bool IsFullDayLeave { get; init; }

    public TimeSpan? FirstPunch { get; init; }
    public TimeSpan? LastPunch { get; init; }
    public IReadOnlyList<LeaveSegment> LeaveSegments { get; init; } = [];

    /// <summary>该日应出勤工时（在职工作日与入职首日工作日基准 8h 扣除请假时长，全天请假与非工作日为 0）。</summary>
    public TimeSpan RequiredWorkTime { get; init; }

    /// <summary>纯打卡有效工时（含外出公干，扣除午休/晚休及与请假重叠时段，精确到秒）。</summary>
    public TimeSpan PunchedWorkTime { get; init; }

    /// <summary>请假占用基准 8h 的有效时长（全天请假为 8h），直接扣减当日应出勤工时与出勤上限。</summary>
    public TimeSpan LeaveCreditedTime { get; init; }

    /// <summary>该日实际计入工时（打卡 + 外出公干 + 迟到宽限，不含请假；入职首日外出公干为 8h，全天请假为 0）。</summary>
    public TimeSpan CreditedWorkTime { get; init; }

    /// <summary>
    /// 考勤异常时段时长（按 HR 规则不计入欠工时，也不能靠其他工作日加班冲抵）：
    /// 全天无打卡且无请假为 8h（旷工/缺卡）；有打卡或部分请假时为未被覆盖的核心工时（迟到/早退/半天缺卡）。
    /// </summary>
    public TimeSpan AnomalyDuration { get; init; }

    /// <summary>
    /// 当日弹性工时盈亏（CreditedWorkTime + AnomalyDuration - RequiredWorkTime；正为余工时，负为欠工时）。
    /// 按 HR 规则一，考勤异常时段不计入欠工时。
    /// </summary>
    public TimeSpan NetDelta => CreditedWorkTime + AnomalyDuration - RequiredWorkTime;

    public AnomalyFlags Anomalies { get; init; }
    public bool AnomalyResolved { get; init; }

    /// <summary>是否包含核心考勤异常（迟到、早退、缺卡）。</summary>
    public bool HasCoreAnomaly =>
        (Anomalies & (AnomalyFlags.Late | AnomalyFlags.EarlyLeave | AnomalyFlags.MissingPunch)) != AnomalyFlags.None;

    /// <summary>是否仅为非全天请假的弱化流程提醒（无迟到/早退/缺卡）。</summary>
    public bool IsOnlyPartialLeaveReminder => Anomalies == AnomalyFlags.PartialLeave;

    public bool HasPendingAnomaly => Anomalies != AnomalyFlags.None && !AnomalyResolved;

    public bool HasPendingCoreAnomaly => HasCoreAnomaly && !AnomalyResolved;

    /// <summary>请假折算扣减的应出勤上限天数（请假有效时长 / 8h，全天请假为 1.0）。</summary>
    public decimal LeaveSalaryDeductionDays { get; init; }

    /// <summary>考勤异常时段折算的薪资扣减天数（异常时长 / 8h；未通过请假或补卡消除前无法靠加班冲抵）。</summary>
    public decimal AnomalySalaryDeductionDays { get; init; }

    /// <summary>扣除月末净欠工时前，该日对“实际出勤天数”的基础贡献。</summary>
    public decimal BaseSalaryAttendanceDays { get; init; }
}

/// <summary>
/// 今日下班时间推算结果。
/// </summary>
public sealed class DepartureRecommendation
{
    /// <summary>今日刚好凑满 8h 有效工时的精确下班时间（若今日已有迟到异常时段，则按剔除异常时段后的非异常工时推算）。</summary>
    public TimeSpan? ExactEightHourDeparture { get; init; }

    /// <summary>兼顾核心工时（17:30 下限，若未被请假覆盖）的满 8h 安全下班时间。</summary>
    public TimeSpan? SafeEightHourDeparture { get; init; }

    /// <summary>是否因早到导致满 8h 早于 17:30（提示避免核心工时早退）。</summary>
    public bool EarlyArrivalNeedsCoreHourWait { get; init; }

    /// <summary>补平截至昨日累计净欠工时后的建议下班时间（若昨日有余工时则反映抵扣后时间）。</summary>
    public TimeSpan? ExactCatchUpDeparture { get; init; }

    /// <summary>兼顾核心工时下限的补平/抵扣后安全下班时间。</summary>
    public TimeSpan? SafeCatchUpDeparture { get; init; }

    /// <summary>今日已发生的迟到异常时段时长（不计入欠工时，不能靠加班抵消，需走请假/补卡处理）。</summary>
    public TimeSpan TodayLateAnomalyDuration { get; init; }
}

/// <summary>
/// 月度或周度统计汇总。
/// </summary>
public sealed class PeriodSummary
{
    public required DateOnly StartDate { get; init; }
    public required DateOnly EndDate { get; init; }
    public required DateOnly ReferenceToday { get; init; }
    public required bool IncludeTodayInStats { get; init; }

    public required IReadOnlyList<DailyCalculationResult> Days { get; init; }

    /// <summary>计薪日 = 区间内 Workday（含调休补班） + StatutoryHoliday（仅三倍工资法定节假日）；双休日/调休休息日不计入。</summary>
    public int PayDays { get; init; }

    /// <summary>在职期间应打卡工作日数（不含入职首日）。</summary>
    public int ActiveWorkdays { get; init; }

    /// <summary>在职期间处于起薪日及之后的应打卡工作日数（不含入职首日）。</summary>
    public int PaidActiveWorkdays { get; init; }

    /// <summary>在职期间入职首日计薪天数（入职首日为计薪日且不早于起薪日时为 1）。</summary>
    public int ActiveOnboardingPayDays { get; init; }

    /// <summary>在职期间的法定节假日数（自动计入实际出勤天数）。</summary>
    public int ActiveStatutoryHolidays { get; init; }

    /// <summary>区间内满勤总目标工时。</summary>
    public TimeSpan TargetWorkTime { get; init; }

    /// <summary>截至统计截止点已累计的计入工时。</summary>
    public TimeSpan CreditedWorkTimeSoFar { get; init; }

    /// <summary>截至统计截止点的累计考勤异常时段总时长（按 HR 规则不计入欠工时）。</summary>
    public TimeSpan AnomalyDurationSoFar { get; init; }

    /// <summary>截至统计截止点的工时净盈亏（正=余工时，负=欠工时；默认不含今日，且不含考勤异常时段）。</summary>
    public TimeSpan NetBalanceSoFar { get; init; }

    /// <summary>截至统计截止点的欠工时（非负）。</summary>
    public TimeSpan OwedWorkTimeSoFar => NetBalanceSoFar < TimeSpan.Zero ? NetBalanceSoFar.Negate() : TimeSpan.Zero;

    /// <summary>截至统计截止点的余工时（非负）。</summary>
    public TimeSpan SurplusWorkTimeSoFar => NetBalanceSoFar > TimeSpan.Zero ? NetBalanceSoFar : TimeSpan.Zero;

    /// <summary>距离满勤还差的总工时（非负）。</summary>
    public TimeSpan RemainingWorkTimeToFullAttendance { get; init; }

    /// <summary>剩余还需打卡的工作日数（含未完结的今日；不含已请全天假、覆盖满 8h/全核心时段请假或入职日）。</summary>
    public int RemainingWorkdaysCount { get; init; }

    /// <summary>均摊到剩余每个工作日需要打满的时长（无剩余工作日时为 null）。</summary>
    public TimeSpan? AverageDailyWorkTimeNeeded { get; init; }

    /// <summary>请假总扣减天数。</summary>
    public decimal LeaveDeductionDays { get; init; }

    /// <summary>考勤异常时段折算扣减天数（无法靠加班冲抵）。</summary>
    public decimal AnomalyDeductionDays { get; init; }

    /// <summary>因净欠工时折算的扣减天数（仅当净盈亏为负时扣减）。</summary>
    public decimal DeficitDeductionDays { get; init; }

    /// <summary>预期实际出勤天数（未来工作日按满勤预估，扣除请假、异常时段与当前净欠工时）。</summary>
    public decimal ExpectedAttendanceDays { get; init; }

    /// <summary>月度薪酬基数（实习津贴 + 住房补贴）。</summary>
    public decimal MonthlySalaryBase { get; init; }

    /// <summary>预期税前实发报酬（按整月计薪日折算）。</summary>
    public decimal ExpectedPreTaxPay { get; init; }

    /// <summary>预期预扣个税（按劳务报酬所得预扣预缴规则：≤800免税，800~4000减800按20%，>4000减20%后按分级预扣率）。</summary>
    public decimal EstimatedTax { get; init; }

    /// <summary>预期税后实际到手报酬（税前报酬 - 预扣个税）。</summary>
    public decimal EstimatedAfterTaxPay { get; init; }

    /// <summary>尚未处理的考勤异常及流程提醒总天数。</summary>
    public int PendingAnomalyCount { get; init; }

    /// <summary>尚未处理的核心考勤异常（迟到/早退/缺卡）天数。</summary>
    public int PendingCoreAnomalyCount { get; init; }

    /// <summary>尚未确认的非全天请假流程提醒天数。</summary>
    public int PendingPartialLeaveReminderCount { get; init; }

    /// <summary>周度统计时是否因跨月进行了截断。</summary>
    public bool IsCrossMonthTruncated { get; init; }

    /// <summary>工时完成百分比（0~100+）。</summary>
    public double WorkTimeCompletionPercent =>
        TargetWorkTime > TimeSpan.Zero
            ? Math.Round(CreditedWorkTimeSoFar.TotalSeconds / TargetWorkTime.TotalSeconds * 100.0, 1)
            : 100.0;
}
