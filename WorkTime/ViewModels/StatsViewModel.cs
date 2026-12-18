using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WorkTime.Models;
using WorkTime.Services;

namespace WorkTime.ViewModels;

public sealed class AnomalyItemViewModel
{
    public DateOnly Date { get; }
    public string DateText => $"{Date:MM月dd日} {TodayViewModel.FormatChineseWeekDay(Date.DayOfWeek)}";
    public string ReasonText { get; }
    public bool IsWeakReminder { get; }
    public string CardBackground => IsWeakReminder ? "#FFFBEB" : "#FEF2F2";
    public string DateColor => IsWeakReminder ? "#92400E" : "#991B1B";
    public string ReasonColor => IsWeakReminder ? "#B45309" : "#DC2626";

    public AnomalyItemViewModel(DailyCalculationResult day)
    {
        Date = day.Date;
        IsWeakReminder = day.IsOnlyPartialLeaveReminder;
        ReasonText = TodayViewModel.FormatAnomalies(day.Anomalies, day.AnomalyDuration);
    }
}

public sealed class CrossMonthWeekSegmentViewModel
{
    public string SegmentTitle { get; }
    public string CreditedDisplay { get; }
    public string TargetDisplay { get; }
    public double CompletionPercent { get; }
    public string CompletionPercentText { get; }
    public string NetBalanceLabel { get; }
    public string NetBalanceDisplay { get; }
    public string NetBalanceColor { get; }
    public bool HasAnomalyDuration { get; }
    public string AnomalyDurationText { get; }

    public CrossMonthWeekSegmentViewModel(PeriodSummary summary, bool includeTodayInStats)
    {
        SegmentTitle = $"{summary.StartDate:yyyy年MM月}段（{summary.StartDate:MM/dd} - {summary.EndDate:MM/dd}）";
        CreditedDisplay = TimeInterval.FormatDuration(summary.CreditedWorkTimeSoFar);
        TargetDisplay = TimeInterval.FormatDuration(summary.TargetWorkTime);
        CompletionPercent = Math.Min(100.0, summary.WorkTimeCompletionPercent);
        CompletionPercentText = $"{summary.WorkTimeCompletionPercent:0.0}%";

        var cutoffPrefix = includeTodayInStats ? "含今日" : "截至昨日";
        if (summary.NetBalanceSoFar < TimeSpan.Zero)
        {
            NetBalanceLabel = $"{cutoffPrefix}欠工时";
            NetBalanceDisplay = TimeInterval.FormatDuration(summary.OwedWorkTimeSoFar);
            NetBalanceColor = "#DC2626";
        }
        else if (summary.NetBalanceSoFar > TimeSpan.Zero)
        {
            NetBalanceLabel = $"{cutoffPrefix}余工时";
            NetBalanceDisplay = TimeInterval.FormatDuration(summary.SurplusWorkTimeSoFar, showSign: true);
            NetBalanceColor = "#16A34A";
        }
        else
        {
            NetBalanceLabel = $"{cutoffPrefix}盈亏";
            NetBalanceDisplay = "0h 00m 00s（持平）";
            NetBalanceColor = "#16A34A";
        }

        HasAnomalyDuration = summary.AnomalyDurationSoFar > TimeSpan.Zero;
        AnomalyDurationText = HasAnomalyDuration
            ? $"考勤异常时段：{TimeInterval.FormatDuration(summary.AnomalyDurationSoFar)}（不计入欠工时）"
            : string.Empty;
    }
}

public partial class StatsViewModel : ViewModelBase
{
    private readonly AppStateService _state;

    [ObservableProperty] private bool _isMonthlyMode = true;
    [ObservableProperty] private DateOnly _anchorDate;
    [ObservableProperty] private bool _includeTodayInStats;

    [ObservableProperty] private string _periodTitle = string.Empty;
    [ObservableProperty] private string _scopeBadgeText = "月度视图";

    // 跨月周截断状态
    [ObservableProperty] private bool _isCrossMonthWeek;
    [ObservableProperty] private bool _isSinglePeriodProgressVisible = true;
    [ObservableProperty] private string _crossMonthNoticeText = string.Empty;

    // 当前视图（未跨月周或月）的工时进度
    [ObservableProperty] private string _creditedWorkTimeDisplay = "0h 00m 00s";
    [ObservableProperty] private string _targetWorkTimeDisplay = "0h 00m 00s";
    [ObservableProperty] private double _completionPercent;
    [ObservableProperty] private string _completionPercentText = "0%";
    [ObservableProperty] private string _netBalanceLabel = "截至昨日盈亏";
    [ObservableProperty] private string _netBalanceDisplay = "0h 00m 00s";
    [ObservableProperty] private string _netBalanceColor = "#16A34A";
    [ObservableProperty] private bool _hasPeriodAnomalyDuration;
    [ObservableProperty] private string _periodAnomalyDurationText = string.Empty;

    // 当月满勤均摊（按周或月查看时，始终给出所属月份的满勤缺口与日均所需时长）
    [ObservableProperty] private string _monthScopeLabel = string.Empty;
    [ObservableProperty] private string _remainingWorkTimeDisplay = "0h 00m 00s";
    [ObservableProperty] private string _remainingWorkdaysText = "0 天";
    [ObservableProperty] private string _averageDailyNeededDisplay = "--";

    // 当月预期报酬
    [ObservableProperty] private string _expectedPreTaxPayDisplay = "¥ 0.00";
    [ObservableProperty] private string _estimatedTaxDisplay = "¥ 0.00";
    [ObservableProperty] private string _estimatedAfterTaxPayDisplay = "¥ 0.00";
    [ObservableProperty] private string _taxBreakdownText = string.Empty;
    [ObservableProperty] private string _salaryBaseBreakdownText = string.Empty;
    [ObservableProperty] private string _payDaysBreakdownText = string.Empty;
    [ObservableProperty] private string _actualAttendanceBreakdownText = string.Empty;
    [ObservableProperty] private string _attendanceRatioText = "0.0%";

    [ObservableProperty] private bool _hasPendingAnomalies;
    [ObservableProperty] private string _pendingAnomalyHeader = "考勤异常：无";

    public ObservableCollection<CrossMonthWeekSegmentViewModel> CrossMonthWeekSegments { get; } = [];
    public ObservableCollection<AnomalyItemViewModel> PendingAnomalies { get; } = [];

    public StatsViewModel(AppStateService state)
    {
        _state = state;
        _anchorDate = _state.GetCurrentWorkDate();
        _state.DataChanged += Refresh;
        Refresh();
    }

    partial void OnIncludeTodayInStatsChanged(bool value) => Refresh();

    public void Refresh()
    {
        var today = _state.GetCurrentWorkDate();

        // 所属月份汇总（用于预期工资与全月满勤均摊）
        var monthRecords = _state.GetMonthRecords(AnchorDate.Year, AnchorDate.Month);
        var monthSummary = _state.Calculator.CalculateMonthSummary(
            _state.Profile,
            AnchorDate.Year,
            AnchorDate.Month,
            monthRecords,
            today,
            IncludeTodayInStats);

        PeriodSummary activeSummary;
        IReadOnlyList<PeriodSummary> activeSegments;
        CrossMonthWeekSegments.Clear();

        if (IsMonthlyMode)
        {
            activeSummary = monthSummary;
            activeSegments = [monthSummary];
            IsCrossMonthWeek = false;
            IsSinglePeriodProgressVisible = true;
            CrossMonthNoticeText = string.Empty;
            ScopeBadgeText = "月度视图";
            PeriodTitle = $"{AnchorDate:yyyy年MM月}";
        }
        else
        {
            var daysSinceMonday = ((int)AnchorDate.DayOfWeek + 6) % 7;
            var monday = AnchorDate.AddDays(-daysSinceMonday);
            var sunday = monday.AddDays(6);
            var weekRecords = _state.GetRangeRecords(monday, sunday);
            activeSegments = _state.Calculator.CalculateWeekSummarySegments(
                _state.Profile,
                AnchorDate,
                weekRecords,
                today,
                IncludeTodayInStats);
            activeSummary = activeSegments.First(s =>
                s.StartDate.Year == AnchorDate.Year && s.StartDate.Month == AnchorDate.Month);

            if (activeSegments.Count > 1)
            {
                IsCrossMonthWeek = true;
                IsSinglePeriodProgressVisible = false;
                ScopeBadgeText = "周度视图（跨月截断）";
                PeriodTitle = $"{monday:MM/dd} - {sunday:MM/dd}";
                CrossMonthNoticeText =
                    $"本周（{monday:MM/dd} - {sunday:MM/dd}）跨 {monday.Month} 月与 {sunday.Month} 月：HR 工时按自然月独立结算、不可跨月冲抵，以下已截断分别计算。";
                foreach (var seg in activeSegments)
                {
                    CrossMonthWeekSegments.Add(new CrossMonthWeekSegmentViewModel(seg, IncludeTodayInStats));
                }
            }
            else
            {
                IsCrossMonthWeek = false;
                IsSinglePeriodProgressVisible = true;
                CrossMonthNoticeText = string.Empty;
                ScopeBadgeText = "周度视图";
                PeriodTitle = $"{monday:MM/dd} - {sunday:MM/dd}";
            }
        }

        // 工时进度（单段月/周视图）
        CreditedWorkTimeDisplay = TimeInterval.FormatDuration(activeSummary.CreditedWorkTimeSoFar);
        TargetWorkTimeDisplay = TimeInterval.FormatDuration(activeSummary.TargetWorkTime);
        CompletionPercent = Math.Min(100.0, activeSummary.WorkTimeCompletionPercent);
        CompletionPercentText = $"{activeSummary.WorkTimeCompletionPercent:0.0}%";

        var cutoffPrefix = IncludeTodayInStats ? "含今日累计" : "截至昨日";
        if (activeSummary.NetBalanceSoFar < TimeSpan.Zero)
        {
            NetBalanceLabel = $"{cutoffPrefix}欠工时";
            NetBalanceDisplay = TimeInterval.FormatDuration(activeSummary.OwedWorkTimeSoFar);
            NetBalanceColor = "#DC2626";
        }
        else if (activeSummary.NetBalanceSoFar > TimeSpan.Zero)
        {
            NetBalanceLabel = $"{cutoffPrefix}余工时";
            NetBalanceDisplay = TimeInterval.FormatDuration(activeSummary.SurplusWorkTimeSoFar, showSign: true);
            NetBalanceColor = "#16A34A";
        }
        else
        {
            NetBalanceLabel = $"{cutoffPrefix}盈亏";
            NetBalanceDisplay = "0h 00m 00s（持平）";
            NetBalanceColor = "#16A34A";
        }

        HasPeriodAnomalyDuration = activeSummary.AnomalyDurationSoFar > TimeSpan.Zero;
        PeriodAnomalyDurationText = HasPeriodAnomalyDuration
            ? $"考勤异常时段：{TimeInterval.FormatDuration(activeSummary.AnomalyDurationSoFar)}（不计入欠工时，不能靠加班冲抵）"
            : string.Empty;

        // 当月均摊指标
        MonthScopeLabel = $"{AnchorDate:yyyy年MM月} 满勤均摊与预期报酬";
        RemainingWorkTimeDisplay = TimeInterval.FormatDuration(monthSummary.RemainingWorkTimeToFullAttendance);
        RemainingWorkdaysText = $"{monthSummary.RemainingWorkdaysCount} 个工作日";
        AverageDailyNeededDisplay = monthSummary.AverageDailyWorkTimeNeeded.HasValue
            ? TimeInterval.FormatDuration(monthSummary.AverageDailyWorkTimeNeeded.Value)
            : "已无剩余工作日";

        // 预期报酬拆分（税前 / 预扣个税 / 税后到手）
        ExpectedPreTaxPayDisplay = $"¥ {monthSummary.ExpectedPreTaxPay:N2}";
        EstimatedTaxDisplay = $"¥ {monthSummary.EstimatedTax:N2}";
        EstimatedAfterTaxPayDisplay = $"¥ {monthSummary.EstimatedAfterTaxPay:N2}";
        TaxBreakdownText = monthSummary.ExpectedPreTaxPay <= 800m
            ? "个税规则：税前未超 800 元起征点，预扣个税为 0。"
            : monthSummary.ExpectedPreTaxPay <= 4000m
                ? "个税规则：税前 ≤ 4000 元，扣除 800 元起征点后按 20% 预扣。"
                : "个税规则：税前 > 4000 元，按劳务报酬减除 20% 费用后按预扣率计算。";

        SalaryBaseBreakdownText = $"月总基数：¥ {_state.Profile.TotalMonthlyBase:N2}（津贴 ¥ {_state.Profile.MonthlyAllowance:N0} + 房补 ¥ {_state.Profile.HousingSubsidy:N0}）";
        var monthHolidays = monthSummary.Days.Count(d => d.DayKind == DayKind.StatutoryHoliday);
        var monthMakeupWorkdays = monthSummary.Days.Count(d =>
            d.DayKind == DayKind.Workday && d.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);
        var monthNormalWorkdays = monthSummary.Days.Count(d =>
            d.DayKind == DayKind.Workday && d.Date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));
        PayDaysBreakdownText =
            $"当月计薪日：{monthSummary.PayDays} 天（法定节假日 {monthHolidays} + 正常工作日 {monthNormalWorkdays} + 调休补班 {monthMakeupWorkdays}，双休/连休不计）";
        var effectivePaidWorkdays = Math.Max(0m, monthSummary.PaidActiveWorkdays - monthSummary.LeaveDeductionDays);
        var unpaidPrePayWorkdays = Math.Max(0, monthSummary.ActiveWorkdays - monthSummary.PaidActiveWorkdays);
        var workdayDetails = new List<string>();
        if (unpaidPrePayWorkdays > 0)
        {
            workdayDetails.Add($"起薪前 -{unpaidPrePayWorkdays}");
        }
        if (monthSummary.LeaveDeductionDays > 0m)
        {
            workdayDetails.Add($"请假 -{monthSummary.LeaveDeductionDays:0.##}");
        }
        var workdayPart = workdayDetails.Count > 0
            ? $"应打卡工作日 {effectivePaidWorkdays:0.##}（原 {monthSummary.ActiveWorkdays}，{string.Join("，", workdayDetails)}）"
            : $"应打卡工作日 {monthSummary.ActiveWorkdays}";
        var onboardingSalaryPart = monthSummary.ActiveOnboardingPayDays > 0
            ? $" + 入职首日 {monthSummary.ActiveOnboardingPayDays}"
            : string.Empty;
        var anomalySalaryPart = monthSummary.AnomalyDeductionDays > 0m
            ? $" - 异常时段 {monthSummary.AnomalyDeductionDays:0.##}"
            : string.Empty;
        ActualAttendanceBreakdownText =
            $"实际出勤：{monthSummary.ExpectedAttendanceDays:0.##} 天（{workdayPart}{onboardingSalaryPart} + 在职法定节假日 {monthSummary.ActiveStatutoryHolidays}{anomalySalaryPart} - 净欠工时折算 {monthSummary.DeficitDeductionDays:0.##}）";
        var ratio = monthSummary.PayDays > 0
            ? monthSummary.ExpectedAttendanceDays / monthSummary.PayDays * 100m
            : 0m;
        AttendanceRatioText = $"折算比例：{ratio:0.##}%";

        // 待处理异常与请假流程提醒列表
        PendingAnomalies.Clear();
        var pendingDays = activeSegments
            .SelectMany(s => s.Days)
            .Where(d => d.HasPendingAnomaly)
            .ToList();
        foreach (var day in pendingDays)
        {
            PendingAnomalies.Add(new AnomalyItemViewModel(day));
        }

        var coreCount = pendingDays.Count(d => d.HasCoreAnomaly);
        var reminderCount = pendingDays.Count(d => d.IsOnlyPartialLeaveReminder);
        HasPendingAnomalies = PendingAnomalies.Count > 0;
        PendingAnomalyHeader = (coreCount, reminderCount) switch
        {
            (0, 0) => "当前周期无待处理考勤异常",
            (> 0, 0) => $"待处理考勤异常（{coreCount} 天）",
            (0, > 0) => $"请假流程提醒（{reminderCount} 天，处理后按正常请假计）",
            _ => $"待处理考勤异常（{coreCount} 天）与请假提醒（{reminderCount} 天）"
        };
    }

    [RelayCommand]
    private void SwitchToMonthly()
    {
        IsMonthlyMode = true;
        Refresh();
    }

    [RelayCommand]
    private void SwitchToWeekly()
    {
        IsMonthlyMode = false;
        Refresh();
    }

    [RelayCommand]
    private void PreviousPeriod()
    {
        AnchorDate = IsMonthlyMode ? AnchorDate.AddMonths(-1) : AnchorDate.AddDays(-7);
        Refresh();
    }

    [RelayCommand]
    private void NextPeriod()
    {
        AnchorDate = IsMonthlyMode ? AnchorDate.AddMonths(1) : AnchorDate.AddDays(7);
        Refresh();
    }

    [RelayCommand]
    private void JumpToCurrent()
    {
        AnchorDate = _state.GetCurrentWorkDate();
        Refresh();
    }

    [RelayCommand]
    private void MarkAnomalyResolved(AnomalyItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var record = _state.GetAttendance(item.Date) ?? new DailyAttendance { WorkDate = item.Date };
        record.AnomalyResolved = true;
        _state.SaveAttendance(record);
    }
}
