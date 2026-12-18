using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WorkTime.Models;
using WorkTime.Services;

namespace WorkTime.ViewModels;

public sealed class LeaveSegmentItemViewModel
{
    public LeaveSegment Segment { get; }
    public string RangeText => Segment.DisplayRange;
    public string NoteText => string.IsNullOrWhiteSpace(Segment.Note) ? "部分请假" : Segment.Note;

    public LeaveSegmentItemViewModel(LeaveSegment segment)
    {
        Segment = segment;
    }
}

public partial class TodayViewModel : ViewModelBase
{
    private readonly AppStateService _state;
    private readonly DispatcherTimer _clockTimer;
    private DailyAttendance _todayRecord = new();
    private bool _isRefreshing;

    [ObservableProperty] private string _workDateTitle = string.Empty;
    [ObservableProperty] private string _dayKindBadge = string.Empty;
    [ObservableProperty] private string _dayKindBadgeColor = "#2563EB";
    [ObservableProperty] private string _currentClockText = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;

    [ObservableProperty] private string _firstPunchDisplay = "--:--:--";
    [ObservableProperty] private string _lastPunchDisplay = "--:--:--";
    [ObservableProperty] private string _liveWorkedDisplay = "0h 00m 00s";
    [ObservableProperty] private string _eightHourDepartureDisplay = "--:--:--";
    [ObservableProperty] private string _catchUpDepartureDisplay = "--:--:--";
    [ObservableProperty] private string _coreHourHint = string.Empty;
    [ObservableProperty] private bool _hasCoreHourHint;

    [ObservableProperty] private string _owedBeforeTodayDisplay = "0h 00m 00s";
    [ObservableProperty] private string _owedBeforeTodayLabel = "截至昨日盈亏";
    [ObservableProperty] private string _owedBeforeTodayColor = "#16A34A";
    [ObservableProperty] private string _avgDailyNeededDisplay = "8h 00m 00s";
    [ObservableProperty] private string _remainingDaysHint = string.Empty;

    [ObservableProperty] private bool _isManualEditExpanded;
    [ObservableProperty] private string _manualFirstPunchInput = string.Empty;
    [ObservableProperty] private string _manualLastPunchInput = string.Empty;

    [ObservableProperty] private bool _isFullDayLeave;
    [ObservableProperty] private bool _anomalyResolved;
    [ObservableProperty] private bool _hasAnomalies;
    [ObservableProperty] private string _anomalySummaryText = string.Empty;
    [ObservableProperty] private string _anomalyBannerBackground = "#FEF2F2";
    [ObservableProperty] private string _anomalyBannerBorder = "#FECACA";
    [ObservableProperty] private string _anomalyBannerForeground = "#DC2626";
    [ObservableProperty] private string _anomalyCheckboxForeground = "#991B1B";
    [ObservableProperty] private string _anomalyCheckboxText = "已在公司系统处理此考勤异常";

    [ObservableProperty] private string _newLeaveStartInput = "08:00";
    [ObservableProperty] private string _newLeaveEndInput = "10:00";
    [ObservableProperty] private string _newLeaveNoteInput = string.Empty;

    [ObservableProperty] private bool _isWorkdayAndActive;

    public ObservableCollection<LeaveSegmentItemViewModel> LeaveSegments { get; } = [];

    public TodayViewModel(AppStateService state)
    {
        _state = state;
        _state.DataChanged += Refresh;

        _clockTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _clockTimer.Tick += (_, _) => UpdateLiveClockAndElapsed();
        _clockTimer.Start();

        Refresh();
    }

    public void Refresh()
    {
        var (workDate, _) = _state.GetCurrentWorkTimestamp();
        var record = _state.GetAttendance(workDate) ?? new DailyAttendance { WorkDate = workDate };
        _todayRecord = record;

        var monthRecords = _state.GetMonthRecords(workDate.Year, workDate.Month);
        var monthSummary = _state.Calculator.CalculateMonthSummary(
            _state.Profile,
            workDate.Year,
            workDate.Month,
            monthRecords,
            workDate,
            includeTodayInStats: false);

        var todayCalc = _state.Calculator.CalculateDay(
            _state.Profile,
            workDate,
            record,
            workDate,
            treatTodayAsFinalized: record.LastPunch.HasValue);

        WorkDateTitle = $"{workDate:yyyy年MM月dd日} {FormatChineseWeekDay(workDate.DayOfWeek)}";
        UpdateDayBadge(todayCalc);

        IsWorkdayAndActive = todayCalc.IsActive && todayCalc.DayKind == DayKind.Workday && !todayCalc.IsOnboardingDay;
        FirstPunchDisplay = TimeInterval.FormatOffset(record.FirstPunch);
        LastPunchDisplay = TimeInterval.FormatOffset(record.LastPunch);
        ManualFirstPunchInput = record.FirstPunch.HasValue ? TimeInterval.FormatOffset(record.FirstPunch) : string.Empty;
        ManualLastPunchInput = record.LastPunch.HasValue ? TimeInterval.FormatOffset(record.LastPunch) : string.Empty;

        _isRefreshing = true;
        try
        {
            IsFullDayLeave = record.IsFullDayLeave;
            AnomalyResolved = record.AnomalyResolved;
        }
        finally
        {
            _isRefreshing = false;
        }

        LeaveSegments.Clear();
        foreach (var seg in record.LeaveSegments)
        {
            LeaveSegments.Add(new LeaveSegmentItemViewModel(seg));
        }

        // 截至昨日欠/余工时
        if (monthSummary.NetBalanceSoFar < TimeSpan.Zero)
        {
            OwedBeforeTodayLabel = "截至昨日欠工时";
            OwedBeforeTodayDisplay = TimeInterval.FormatDuration(monthSummary.OwedWorkTimeSoFar);
            OwedBeforeTodayColor = "#DC2626";
        }
        else if (monthSummary.NetBalanceSoFar > TimeSpan.Zero)
        {
            OwedBeforeTodayLabel = "截至昨日余工时";
            OwedBeforeTodayDisplay = TimeInterval.FormatDuration(monthSummary.SurplusWorkTimeSoFar, showSign: true);
            OwedBeforeTodayColor = "#16A34A";
        }
        else
        {
            OwedBeforeTodayLabel = "截至昨日盈亏";
            OwedBeforeTodayDisplay = "0h 00m 00s（持平）";
            OwedBeforeTodayColor = "#16A34A";
        }

        AvgDailyNeededDisplay = monthSummary.AverageDailyWorkTimeNeeded.HasValue
            ? TimeInterval.FormatDuration(monthSummary.AverageDailyWorkTimeNeeded.Value)
            : "本月已完结";
        RemainingDaysHint = monthSummary.RemainingWorkdaysCount > 0
            ? $"剩余 {monthSummary.RemainingWorkdaysCount} 个工作日（含今日），距满勤还差 {TimeInterval.FormatDuration(monthSummary.RemainingWorkTimeToFullAttendance)}"
            : "本月已无剩余待打卡工作日";

        // 建议下班时间推算
        var recommendation = _state.Calculator.RecommendDeparture(record, monthSummary.NetBalanceSoFar, _state.Profile.RuleConfig);
        EightHourDepartureDisplay = recommendation.SafeEightHourDeparture.HasValue
            ? TimeInterval.FormatOffset(recommendation.SafeEightHourDeparture)
            : "--:--:--";
        CatchUpDepartureDisplay = recommendation.SafeCatchUpDeparture.HasValue
            ? TimeInterval.FormatOffset(recommendation.SafeCatchUpDeparture)
            : "--:--:--";

        var hints = new List<string>();
        if (recommendation.EarlyArrivalNeedsCoreHourWait && recommendation.ExactEightHourDeparture.HasValue)
        {
            hints.Add($"早到满 8h 时间为 {TimeInterval.FormatOffset(recommendation.ExactEightHourDeparture)}，但核心工时至 17:30，建议不早于 17:30 下班。");
        }

        if (recommendation.TodayLateAnomalyDuration > TimeSpan.Zero)
        {
            hints.Add($"今日迟到异常 {TimeInterval.FormatDuration(recommendation.TodayLateAnomalyDuration)} 不计入欠工时（无法靠加班抵消，需请假/补卡处理）；下班时间按非异常工时推算。");
        }

        HasCoreHourHint = hints.Count > 0;
        CoreHourHint = string.Join("\n", hints);

        // 异常/请假流程提醒（非全天请假弱化提醒样式，处理后按正常请假计）
        HasAnomalies = todayCalc.Anomalies != AnomalyFlags.None;
        AnomalySummaryText = FormatAnomalies(todayCalc.Anomalies, todayCalc.AnomalyDuration);
        if (todayCalc.IsOnlyPartialLeaveReminder)
        {
            AnomalyBannerBackground = "#FFFBEB";
            AnomalyBannerBorder = "#FDE68A";
            AnomalyBannerForeground = "#B45309";
            AnomalyCheckboxForeground = "#92400E";
            AnomalyCheckboxText = "已在公司系统处理此请假流程";
        }
        else
        {
            AnomalyBannerBackground = "#FEF2F2";
            AnomalyBannerBorder = "#FECACA";
            AnomalyBannerForeground = "#DC2626";
            AnomalyCheckboxForeground = "#991B1B";
            AnomalyCheckboxText = "已在公司系统处理此考勤异常";
        }

        UpdateLiveClockAndElapsed();
    }

    private void UpdateLiveClockAndElapsed()
    {
        var now = DateTime.Now;
        var (workDate, nowOffset) = TimeInterval.FromDateTime(now);
        CurrentClockText = now.ToString("HH:mm:ss");

        // 跨考勤日（凌晨 5 点）时自动刷新整页
        if (workDate != _todayRecord.WorkDate)
        {
            Refresh();
            return;
        }

        if (_todayRecord.IsFullDayLeave)
        {
            LiveWorkedDisplay = "0h 00m 00s（全天请假）";
            return;
        }

        if (!IsWorkdayAndActive)
        {
            LiveWorkedDisplay = "非打卡工作日";
            return;
        }

        var rules = _state.Profile.RuleConfig ?? AttendanceRuleConfig.CreateDefault();
        var endOffset = _todayRecord.LastPunch ?? (nowOffset > _todayRecord.FirstPunch ? nowOffset : _todayRecord.FirstPunch);
        var rawPunchIntervals = new List<TimeInterval>();
        if (_todayRecord.FirstPunch.HasValue && endOffset.HasValue && endOffset.Value > _todayRecord.FirstPunch.Value)
        {
            rawPunchIntervals = IntervalMath.Subtract(
                [new TimeInterval(_todayRecord.FirstPunch.Value, endOffset.Value)],
                rules.RestIntervals);
        }

        var businessTripIntervals = IntervalMath.Subtract(
            _todayRecord.LeaveSegments.Where(s => s.Kind == LeaveSegmentKind.BusinessTrip).Select(s => s.ToInterval()),
            rules.RestIntervals);
        var leaveIntervals = IntervalMath.Intersect(
            _todayRecord.LeaveSegments.Where(s => s.Kind == LeaveSegmentKind.Leave).Select(s => s.ToInterval()),
            rules.StandardWorkIntervals);

        var workedIntervals = IntervalMath.Subtract(
            IntervalMath.Union(rawPunchIntervals, businessTripIntervals),
            leaveIntervals);
        var worked = IntervalMath.TotalDuration(workedIntervals);
        var leaveDuration = IntervalMath.TotalDuration(leaveIntervals);
        if (leaveDuration > TimeSpan.Zero)
        {
            var required = rules.StandardDailyHours > leaveDuration
                ? rules.StandardDailyHours - leaveDuration
                : TimeSpan.Zero;
            LiveWorkedDisplay = $"{TimeInterval.FormatDuration(worked)}（应出勤 {TimeInterval.FormatDuration(required)}）";
        }
        else
        {
            LiveWorkedDisplay = TimeInterval.FormatDuration(worked);
        }
    }

    private void UpdateDayBadge(DailyCalculationResult calc)
    {
        if (calc.IsBeforeHire)
        {
            DayKindBadge = "入职前";
            DayKindBadgeColor = "#6B7280";
        }
        else if (calc.IsAfterLeave)
        {
            DayKindBadge = "已离职";
            DayKindBadgeColor = "#6B7280";
        }
        else if (calc.IsOnboardingDay)
        {
            DayKindBadge = calc.IsBeforePayStart ? "入职首日（外出公干 · 不计薪）" : "入职首日（外出公干）";
            DayKindBadgeColor = calc.IsBeforePayStart ? "#64748B" : "#0EA5E9";
        }
        else if (calc.IsBeforePayStart)
        {
            DayKindBadge = calc.DayKind == DayKind.Weekend ? "双休日（起薪前）" : "起薪前（不计薪）";
            DayKindBadgeColor = "#64748B";
        }
        else if (calc.DayKind == DayKind.StatutoryHoliday)
        {
            DayKindBadge = string.IsNullOrWhiteSpace(calc.HolidayName) ? "法定节假日（带薪）" : $"{calc.HolidayName}（带薪）";
            DayKindBadgeColor = "#16A34A";
        }
        else if (calc.DayKind == DayKind.Weekend)
        {
            DayKindBadge = "双休日";
            DayKindBadgeColor = "#64748B";
        }
        else
        {
            DayKindBadge = string.IsNullOrWhiteSpace(calc.HolidayName) || calc.HolidayName == "工作日"
                ? "正常工作日"
                : calc.HolidayName;
            DayKindBadgeColor = "#2563EB";
        }
    }

    [RelayCommand]
    private void PunchInNow()
    {
        var (workDate, offset) = _state.GetCurrentWorkTimestamp();
        var record = _state.GetAttendance(workDate) ?? new DailyAttendance { WorkDate = workDate };
        record.FirstPunch = offset;
        record.IsFullDayLeave = false;
        _state.SaveAttendance(record);
        StatusMessage = $"已记录上班打卡：{TimeInterval.FormatOffset(offset)}";
    }

    [RelayCommand]
    private void PunchOutNow()
    {
        var (workDate, offset) = _state.GetCurrentWorkTimestamp();
        var record = _state.GetAttendance(workDate) ?? new DailyAttendance { WorkDate = workDate };
        if (record.FirstPunch.HasValue && offset <= record.FirstPunch.Value)
        {
            StatusMessage = "下班时间必须晚于上班打卡时间。";
            return;
        }

        record.LastPunch = offset;
        record.IsFullDayLeave = false;
        _state.SaveAttendance(record);
        StatusMessage = $"已记录下班打卡：{TimeInterval.FormatOffset(offset)}";
    }

    [RelayCommand]
    private void ToggleManualEdit() => IsManualEditExpanded = !IsManualEditExpanded;

    [RelayCommand]
    private void SaveManualPunches()
    {
        var workDate = _todayRecord.WorkDate;
        var record = _state.GetAttendance(workDate) ?? new DailyAttendance { WorkDate = workDate };

        TimeSpan? parsedFirst = null;
        TimeSpan? parsedLast = null;

        if (!string.IsNullOrWhiteSpace(ManualFirstPunchInput))
        {
            if (!TimeInterval.TryParseOffset(ManualFirstPunchInput, out var f))
            {
                StatusMessage = "上班时间格式无效（示例：08:30:00 或 次日 00:15:00）。";
                return;
            }

            parsedFirst = f;
        }

        if (!string.IsNullOrWhiteSpace(ManualLastPunchInput))
        {
            if (!TimeInterval.TryParseOffset(ManualLastPunchInput, out var l))
            {
                StatusMessage = "下班时间格式无效（示例：18:30:00 或 次日 01:15:00）。";
                return;
            }

            parsedLast = l;
        }

        if (parsedFirst.HasValue && parsedLast.HasValue && parsedLast.Value <= parsedFirst.Value)
        {
            StatusMessage = "下班时间必须晚于上班时间。";
            return;
        }

        record.FirstPunch = parsedFirst;
        record.LastPunch = parsedLast;
        _state.SaveAttendance(record);
        StatusMessage = "已保存手动打卡时间。";
    }

    [RelayCommand]
    private void ClearTodayPunches()
    {
        var record = _state.GetAttendance(_todayRecord.WorkDate) ?? new DailyAttendance { WorkDate = _todayRecord.WorkDate };
        record.FirstPunch = null;
        record.LastPunch = null;
        _state.SaveAttendance(record);
        StatusMessage = "已清空今日打卡时间。";
    }

    partial void OnIsFullDayLeaveChanged(bool value)
    {
        if (_isRefreshing)
        {
            return;
        }

        var record = _state.GetAttendance(_todayRecord.WorkDate) ?? new DailyAttendance { WorkDate = _todayRecord.WorkDate };
        if (record.IsFullDayLeave == value)
        {
            return;
        }

        record.IsFullDayLeave = value;
        _state.SaveAttendance(record);
        StatusMessage = value ? "已设为全天请假（扣减当日 8h 应出勤上限，不计入欠工时）。" : "已取消全天请假。";
    }

    partial void OnAnomalyResolvedChanged(bool value)
    {
        if (_isRefreshing)
        {
            return;
        }

        var record = _state.GetAttendance(_todayRecord.WorkDate) ?? new DailyAttendance { WorkDate = _todayRecord.WorkDate };
        if (record.AnomalyResolved == value)
        {
            return;
        }

        record.AnomalyResolved = value;
        _state.SaveAttendance(record);
    }

    [RelayCommand]
    private void ApplyLeavePreset(string preset)
    {
        var parts = preset.Split('-');
        if (parts.Length == 2)
        {
            NewLeaveStartInput = parts[0];
            NewLeaveEndInput = parts[1];
        }
    }

    [RelayCommand]
    private void AddLeaveSegment()
    {
        if (!TimeInterval.TryParseOffset(NewLeaveStartInput, out var start) ||
            !TimeInterval.TryParseOffset(NewLeaveEndInput, out var end))
        {
            StatusMessage = "请假时段格式无效（示例：08:00 至 10:00）。";
            return;
        }

        if (end <= start)
        {
            StatusMessage = "请假结束时间必须晚于开始时间。";
            return;
        }

        var record = _state.GetAttendance(_todayRecord.WorkDate) ?? new DailyAttendance { WorkDate = _todayRecord.WorkDate };
        record.IsFullDayLeave = false;
        record.LeaveSegments.Add(new LeaveSegment
        {
            WorkDate = _todayRecord.WorkDate,
            StartOffset = start,
            EndOffset = end,
            Note = NewLeaveNoteInput.Trim()
        });
        _state.SaveAttendance(record);
        NewLeaveNoteInput = string.Empty;
        StatusMessage = $"已添加请假时段 {TimeInterval.FormatOffset(start, false)} - {TimeInterval.FormatOffset(end, false)}。";
    }

    [RelayCommand]
    private void RemoveLeaveSegment(LeaveSegmentItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var record = _state.GetAttendance(_todayRecord.WorkDate);
        if (record is null)
        {
            return;
        }

        var target = record.LeaveSegments.FirstOrDefault(s =>
            s.StartOffset == item.Segment.StartOffset && s.EndOffset == item.Segment.EndOffset);
        if (target is not null)
        {
            record.LeaveSegments.Remove(target);
            _state.SaveAttendance(record);
            StatusMessage = "已移除该请假时段。";
        }
    }

    public static string FormatAnomalies(AnomalyFlags flags, TimeSpan anomalyDuration = default)
    {
        if (flags == AnomalyFlags.None)
        {
            return string.Empty;
        }

        if (flags == AnomalyFlags.PartialLeave)
        {
            return "请假流程提醒：非全天请假（需在公司系统处理，处理后按正常请假计）";
        }

        var parts = new List<string>();
        if (flags.HasFlag(AnomalyFlags.Late)) parts.Add("9:00 后迟到");
        if (flags.HasFlag(AnomalyFlags.EarlyLeave)) parts.Add("17:30 前早退");
        if (flags.HasFlag(AnomalyFlags.MissingPunch)) parts.Add("缺卡");
        if (flags.HasFlag(AnomalyFlags.PartialLeave)) parts.Add("非全天请假待确认");

        var text = "待处理考勤异常：" + string.Join("、", parts);
        if (anomalyDuration > TimeSpan.Zero)
        {
            text += $"（异常时段 {TimeInterval.FormatDuration(anomalyDuration)} 不计入欠工时）";
        }

        return text;
    }

    public static string FormatChineseWeekDay(DayOfWeek dayOfWeek) => dayOfWeek switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        DayOfWeek.Sunday => "周日",
        _ => string.Empty
    };
}
