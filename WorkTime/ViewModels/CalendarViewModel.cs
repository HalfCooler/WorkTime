using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WorkTime.Models;
using WorkTime.Services;

namespace WorkTime.ViewModels;

public sealed partial class CalendarDayCellViewModel : ObservableObject
{
    public DateOnly Date { get; }
    public bool IsCurrentScope { get; }
    public bool IsToday { get; }
    public string DayNumberText => Date.Day.ToString();
    public string ShortTag { get; }
    public string HoursText { get; }
    public string StatusColor { get; }
    public double CellOpacity => IsCurrentScope ? 1.0 : 0.35;

    [ObservableProperty] private bool _isSelected;

    public CalendarDayCellViewModel(
        DateOnly date,
        bool isCurrentScope,
        bool isToday,
        DailyCalculationResult calc,
        TimeSpan? displayCreditedWorkTime = null)
    {
        Date = date;
        IsCurrentScope = isCurrentScope;
        IsToday = isToday;

        var creditedForDisplay = displayCreditedWorkTime ?? calc.CreditedWorkTime;
        var isSpreadPreview = displayCreditedWorkTime.HasValue;
        var displayNetDelta = isSpreadPreview
            ? creditedForDisplay + calc.AnomalyDuration - calc.RequiredWorkTime
            : calc.NetDelta;

        var isMakeupWorkday = calc.DayKind == DayKind.Workday &&
                              (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ||
                               calc.HolidayName.Contains("补班", StringComparison.Ordinal) ||
                               calc.HolidayName.Contains("调休", StringComparison.Ordinal));
        var isHolidayAdjustedRest = calc.DayKind == DayKind.Weekend &&
                                    (calc.HolidayName.Contains("调休", StringComparison.Ordinal) ||
                                     calc.HolidayName.Contains("连休", StringComparison.Ordinal) ||
                                     calc.HolidayName.Contains("补休", StringComparison.Ordinal));

        if (calc.IsBeforeHire || calc.IsAfterLeave)
        {
            ShortTag = calc.DayKind switch
            {
                DayKind.StatutoryHoliday => "法定",
                DayKind.Weekend => isHolidayAdjustedRest ? "调休" : "休",
                _ => isMakeupWorkday ? "补班" : "班"
            };
            HoursText = calc.IsBeforeHire ? "未入" : "离职";
            StatusColor = calc.DayKind == DayKind.StatutoryHoliday ? "#86EFAC" : "#94A3B8";
        }
        else if (calc.IsOnboardingDay)
        {
            ShortTag = "入职";
            HoursText = calc.IsBeforePayStart
                ? "不计薪"
                : calc.DayKind == DayKind.Workday
                    ? "公干"
                    : calc.BaseSalaryAttendanceDays > 0m ? "带薪" : "休";
            StatusColor = calc.IsBeforePayStart ? "#94A3B8" : "#0EA5E9";
        }
        else if (calc.IsBeforePayStart)
        {
            if (calc.DayKind == DayKind.Weekend)
            {
                ShortTag = isHolidayAdjustedRest ? "调休" : "休";
                HoursText = string.Empty;
                StatusColor = "#64748B";
            }
            else
            {
                ShortTag = calc.DayKind == DayKind.StatutoryHoliday
                    ? "法定"
                    : isMakeupWorkday ? "补班" : "班";
                HoursText = "不计薪";
                StatusColor = "#94A3B8";
            }
        }
        else if (calc.DayKind == DayKind.StatutoryHoliday)
        {
            ShortTag = "法定";
            HoursText = "带薪";
            StatusColor = "#16A34A";
        }
        else if (calc.DayKind == DayKind.Weekend)
        {
            ShortTag = isHolidayAdjustedRest ? "调休" : "休";
            HoursText = string.Empty;
            StatusColor = "#64748B";
        }
        else if (calc.IsFullDayLeave || (calc.LeaveCreditedTime > TimeSpan.Zero && calc.RequiredWorkTime == TimeSpan.Zero))
        {
            ShortTag = "请假";
            HoursText = "全天";
            StatusColor = "#3B82F6";
        }
        else if (calc.HasPendingCoreAnomaly)
        {
            ShortTag = "异常";
            HoursText = creditedForDisplay > TimeSpan.Zero ? FormatHours(creditedForDisplay) : "缺";
            StatusColor = "#EF4444";
        }
        else if (calc.HasPendingAnomaly)
        {
            ShortTag = "待办";
            HoursText = creditedForDisplay > TimeSpan.Zero ? FormatHours(creditedForDisplay) : "假";
            StatusColor = "#F59E0B";
        }
        else if (creditedForDisplay > TimeSpan.Zero || calc.CreditedWorkTime > TimeSpan.Zero || calc.LeaveCreditedTime > TimeSpan.Zero)
        {
            ShortTag = displayNetDelta < TimeSpan.Zero ? "欠" : "满";
            HoursText = FormatHours(creditedForDisplay);
            StatusColor = displayNetDelta < TimeSpan.Zero ? "#F59E0B" : "#16A34A";
        }
        else
        {
            ShortTag = isMakeupWorkday ? "补班" : "班";
            HoursText = string.Empty;
            StatusColor = "#CBD5E1";
        }
    }

    private static string FormatHours(TimeSpan hours) => $"{hours.TotalHours:0.0}h";
}

public partial class CalendarViewModel : ViewModelBase
{
    private readonly AppStateService _state;

    [ObservableProperty] private bool _isMonthView = true;
    [ObservableProperty] private DateOnly _anchorDate;
    [ObservableProperty] private DateOnly _selectedDate;
    [ObservableProperty] private string _periodHeaderText = string.Empty;

    [ObservableProperty] private string _selectedDateHeader = string.Empty;
    [ObservableProperty] private string _selectedDaySummaryText = string.Empty;
    [ObservableProperty] private string _editFirstPunch = string.Empty;
    [ObservableProperty] private string _editLastPunch = string.Empty;
    [ObservableProperty] private bool _editIsFullDayLeave;
    [ObservableProperty] private bool _editAnomalyResolved;
    [ObservableProperty] private string _editNote = string.Empty;
    [ObservableProperty] private string _editLeaveStart = "10:00";
    [ObservableProperty] private string _editLeaveEnd = "12:00";
    [ObservableProperty] private string _editLeaveNote = string.Empty;
    [ObservableProperty] private string _selectedDayOverrideText = string.Empty;
    [ObservableProperty] private string _feedbackMessage = string.Empty;
    [ObservableProperty] private bool _selectedDayHasAnomalies;
    [ObservableProperty] private string _selectedDayAnomalyText = string.Empty;
    [ObservableProperty] private string _selectedDayAnomalyBackground = "#FEF2F2";
    [ObservableProperty] private string _selectedDayAnomalyForeground = "#DC2626";
    [ObservableProperty] private string _selectedDayAnomalyCheckboxForeground = "#991B1B";
    [ObservableProperty] private string _selectedDayAnomalyCheckboxText = "已处理此日考勤异常";
    [ObservableProperty] private bool _isCrossMonthWeekView;
    [ObservableProperty] private string _crossMonthWeekHint = string.Empty;
    [ObservableProperty] private bool _spreadExcessHours;
    [ObservableProperty] private string _spreadExcessHint = string.Empty;

    public ObservableCollection<CalendarDayCellViewModel> DayCells { get; } = [];
    public ObservableCollection<LeaveSegmentItemViewModel> SelectedDayLeaves { get; } = [];

    public CalendarViewModel(AppStateService state)
    {
        _state = state;
        var today = _state.GetCurrentWorkDate();
        _anchorDate = today;
        _selectedDate = today;
        _state.DataChanged += Refresh;

        Refresh();
    }

    public void Refresh()
    {
        var today = _state.GetCurrentWorkDate();
        DateOnly gridStart;
        DateOnly gridEnd;

        if (IsMonthView)
        {
            var firstOfMonth = new DateOnly(AnchorDate.Year, AnchorDate.Month, 1);
            var lastOfMonth = new DateOnly(AnchorDate.Year, AnchorDate.Month, DateTime.DaysInMonth(AnchorDate.Year, AnchorDate.Month));
            PeriodHeaderText = $"{AnchorDate:yyyy年MM月}";
            IsCrossMonthWeekView = false;
            CrossMonthWeekHint = string.Empty;

            var startOffset = ((int)firstOfMonth.DayOfWeek + 6) % 7; // 周一=0
            gridStart = firstOfMonth.AddDays(-startOffset);
            var endOffset = 6 - (((int)lastOfMonth.DayOfWeek + 6) % 7);
            gridEnd = lastOfMonth.AddDays(endOffset);
        }
        else
        {
            var daysSinceMonday = ((int)AnchorDate.DayOfWeek + 6) % 7;
            gridStart = AnchorDate.AddDays(-daysSinceMonday);
            gridEnd = gridStart.AddDays(6);
            var crossesMonth = gridStart.Year != gridEnd.Year || gridStart.Month != gridEnd.Month;
            IsCrossMonthWeekView = crossesMonth;
            PeriodHeaderText = crossesMonth
                ? $"{gridStart:MM月dd日} - {gridEnd:MM月dd日}（跨月）"
                : $"{gridStart:MM月dd日} - {gridEnd:MM月dd日}";
            CrossMonthWeekHint = crossesMonth
                ? $"本周跨 {gridStart.Month} 月与 {gridEnd.Month} 月：HR 工时按自然月独立结算，不可跨月补工时。"
                : string.Empty;
        }

        var records = _state.GetRangeRecords(gridStart, gridEnd);
        var dayEntries = new List<(DateOnly Date, bool InScope, DailyCalculationResult Calc)>();

        for (var d = gridStart; d <= gridEnd; d = d.AddDays(1))
        {
            records.TryGetValue(d, out var rec);
            var calc = _state.Calculator.CalculateDay(_state.Profile, d, rec, today);
            var inScope = !IsMonthView || (d.Year == AnchorDate.Year && d.Month == AnchorDate.Month);
            dayEntries.Add((d, inScope, calc));
        }

        IReadOnlyDictionary<DateOnly, TimeSpan>? spreadByDate = null;
        if (SpreadExcessHours)
        {
            var todayRecord = _state.GetAttendance(today);
            var todaySettled = todayRecord?.LastPunch.HasValue == true || todayRecord?.IsFullDayLeave == true;
            var cutoff = todaySettled ? today : today.AddDays(-1);
            var standard = _state.Profile.RuleConfig.StandardDailyHours;

            var snapshots = dayEntries
                .Where(x => x.InScope)
                .Select(x => new AttendanceRedistribution.DayHoursSnapshot(
                    x.Date,
                    x.Calc.CreditedWorkTime,
                    x.Calc.RequiredWorkTime,
                    x.Calc.AnomalyDuration))
                .ToList();

            var fillResult = AttendanceRedistribution.FillDeficitsWithExcess(snapshots, standard, cutoff);
            spreadByDate = fillResult.DisplayCreditedWorkTime;

            var cutoffLabel = todaySettled
                ? $"今天（{cutoff:MM/dd} 已下班结算）"
                : $"昨天（{cutoff:MM/dd}；今天尚未下班结算）";

            if (fillResult.RemainingExcess > TimeSpan.Zero)
            {
                SpreadExcessHint =
                    $"还剩 {TimeInterval.FormatDuration(fillResult.RemainingExcess)} 工时可抵消（已补齐至{cutoffLabel}，仅预览）。";
            }
            else if (fillResult.TotalDeficitFilled > TimeSpan.Zero)
            {
                SpreadExcessHint =
                    $"超额工时已全部用于补齐欠工时（至{cutoffLabel}，仅预览，不改记录）。";
            }
            else
            {
                SpreadExcessHint =
                    $"截止{cutoffLabel}没有可抽出的超额或可补的欠工时，展示与实际一致。";
            }
        }
        else
        {
            SpreadExcessHint = string.Empty;
        }

        DayCells.Clear();
        foreach (var (date, inScope, calc) in dayEntries)
        {
            TimeSpan? displayHours = null;
            if (spreadByDate is not null && spreadByDate.TryGetValue(date, out var spreadHours))
            {
                displayHours = spreadHours;
            }

            DayCells.Add(new CalendarDayCellViewModel(date, inScope, date == today, calc, displayHours)
            {
                IsSelected = date == SelectedDate
            });
        }

        LoadSelectedDayEditor();
    }

    partial void OnSpreadExcessHoursChanged(bool value) => Refresh();

    private void LoadSelectedDayEditor()
    {
        var today = _state.GetCurrentWorkDate();
        var record = _state.GetAttendance(SelectedDate) ?? new DailyAttendance { WorkDate = SelectedDate };
        var calc = _state.Calculator.CalculateDay(_state.Profile, SelectedDate, record, today);

        SelectedDateHeader = $"{SelectedDate:yyyy年MM月dd日} {TodayViewModel.FormatChineseWeekDay(SelectedDate.DayOfWeek)} · {calc.HolidayName}";
        if (calc.IsOnboardingDay)
        {
            if (calc.DayKind == DayKind.Workday)
            {
                SelectedDaySummaryText = calc.IsBeforePayStart
                    ? $"入职首日：公司统一维护为外出公干（{TimeInterval.FormatDuration(calc.CreditedWorkTime)}），起薪日前不计薪。"
                    : $"入职首日：公司统一维护为外出公干（{TimeInterval.FormatDuration(calc.CreditedWorkTime)}），正常计薪。";
            }
            else
            {
                SelectedDaySummaryText = calc.IsBeforePayStart
                    ? "入职首日：起薪日前不计薪。"
                    : calc.BaseSalaryAttendanceDays > 0m
                        ? "入职首日：免打卡，法定节假日带薪。"
                        : "入职首日：非工作日。";
            }
        }
        else if (calc.IsBeforePayStart)
        {
            if (calc.DayKind == DayKind.Workday)
            {
                SelectedDaySummaryText =
                    $"起薪日前（不计薪） | 打卡：{TimeInterval.FormatDuration(calc.PunchedWorkTime)} | 计入：{TimeInterval.FormatDuration(calc.CreditedWorkTime)} | 盈亏：{TimeInterval.FormatDuration(calc.NetDelta, showSign: true)}";
            }
            else
            {
                SelectedDaySummaryText = "入职后、起薪日前日期，不计薪。";
            }
        }
        else if (calc.IsActive)
        {
            var requiredPart = calc.LeaveCreditedTime > TimeSpan.Zero
                ? $" | 应出勤：{TimeInterval.FormatDuration(calc.RequiredWorkTime)}"
                : string.Empty;
            var anomalyPart = calc.AnomalyDuration > TimeSpan.Zero
                ? $" | 异常时段：{TimeInterval.FormatDuration(calc.AnomalyDuration)}"
                : string.Empty;
            SelectedDaySummaryText =
                $"打卡：{TimeInterval.FormatDuration(calc.PunchedWorkTime)} | 请假：{TimeInterval.FormatDuration(calc.LeaveCreditedTime)}{requiredPart}{anomalyPart} | 计入：{TimeInterval.FormatDuration(calc.CreditedWorkTime)} | 盈亏：{TimeInterval.FormatDuration(calc.NetDelta, showSign: true)}";
        }
        else
        {
            SelectedDaySummaryText = calc.IsBeforeHire
                ? "入职前日期，不计个人出勤（若为工作日或法定节假日，仍计入当月计薪日）。"
                : "离职后日期，不计工时与薪资。";
        }

        EditFirstPunch = record.FirstPunch.HasValue ? TimeInterval.FormatOffset(record.FirstPunch) : string.Empty;
        EditLastPunch = record.LastPunch.HasValue ? TimeInterval.FormatOffset(record.LastPunch) : string.Empty;
        EditIsFullDayLeave = record.IsFullDayLeave;
        EditAnomalyResolved = record.AnomalyResolved;
        EditNote = record.Note;

        SelectedDayHasAnomalies = calc.Anomalies != AnomalyFlags.None;
        SelectedDayAnomalyText = TodayViewModel.FormatAnomalies(calc.Anomalies, calc.AnomalyDuration);
        if (calc.IsOnlyPartialLeaveReminder)
        {
            SelectedDayAnomalyBackground = "#FFFBEB";
            SelectedDayAnomalyForeground = "#B45309";
            SelectedDayAnomalyCheckboxForeground = "#92400E";
            SelectedDayAnomalyCheckboxText = "已处理此日请假流程";
        }
        else
        {
            SelectedDayAnomalyBackground = "#FEF2F2";
            SelectedDayAnomalyForeground = "#DC2626";
            SelectedDayAnomalyCheckboxForeground = "#991B1B";
            SelectedDayAnomalyCheckboxText = "已处理此日考勤异常";
        }

        SelectedDayOverrideText = _state.Calendar.HasUserOverride(SelectedDate)
            ? $"已手动覆盖为：{HolidayCalendarService.GetKindPayrollDescription(calc.DayKind)}"
            : $"默认日历类型：{HolidayCalendarService.GetKindPayrollDescription(calc.DayKind)}";

        SelectedDayLeaves.Clear();
        foreach (var seg in record.LeaveSegments)
        {
            SelectedDayLeaves.Add(new LeaveSegmentItemViewModel(seg));
        }
    }

    [RelayCommand]
    private void SwitchToMonthView()
    {
        IsMonthView = true;
        Refresh();
    }

    [RelayCommand]
    private void SwitchToWeekView()
    {
        IsMonthView = false;
        AnchorDate = SelectedDate;
        Refresh();
    }

    [RelayCommand]
    private void PreviousPeriod()
    {
        AnchorDate = IsMonthView ? AnchorDate.AddMonths(-1) : AnchorDate.AddDays(-7);
        Refresh();
    }

    [RelayCommand]
    private void NextPeriod()
    {
        AnchorDate = IsMonthView ? AnchorDate.AddMonths(1) : AnchorDate.AddDays(7);
        Refresh();
    }

    [RelayCommand]
    private void GoToToday()
    {
        var today = _state.GetCurrentWorkDate();
        AnchorDate = today;
        SelectedDate = today;
        Refresh();
    }

    [RelayCommand]
    private void SelectDay(CalendarDayCellViewModel? cell)
    {
        if (cell is null)
        {
            return;
        }

        SelectedDate = cell.Date;
        if (IsMonthView && (cell.Date.Year != AnchorDate.Year || cell.Date.Month != AnchorDate.Month))
        {
            AnchorDate = cell.Date;
            Refresh();
            return;
        }

        foreach (var item in DayCells)
        {
            item.IsSelected = item.Date == SelectedDate;
        }

        FeedbackMessage = string.Empty;
        LoadSelectedDayEditor();
    }

    [RelayCommand]
    private void SaveSelectedDay()
    {
        var record = _state.GetAttendance(SelectedDate) ?? new DailyAttendance { WorkDate = SelectedDate };

        TimeSpan? first = null;
        TimeSpan? last = null;

        if (!string.IsNullOrWhiteSpace(EditFirstPunch))
        {
            if (!TimeInterval.TryParseOffset(EditFirstPunch, out var f))
            {
                FeedbackMessage = "上班打卡时间格式无效（示例：08:30:00）。";
                return;
            }

            first = f;
        }

        if (!string.IsNullOrWhiteSpace(EditLastPunch))
        {
            if (!TimeInterval.TryParseOffset(EditLastPunch, out var l))
            {
                FeedbackMessage = "下班打卡时间格式无效（示例：18:00:00 或 次日 00:30:00）。";
                return;
            }

            last = l;
        }

        if (first.HasValue && last.HasValue && last.Value <= first.Value)
        {
            FeedbackMessage = "下班时间必须晚于上班时间。";
            return;
        }

        record.FirstPunch = first;
        record.LastPunch = last;
        record.IsFullDayLeave = EditIsFullDayLeave;
        record.AnomalyResolved = EditAnomalyResolved;
        record.Note = EditNote.Trim();
        _state.SaveAttendance(record);
        FeedbackMessage = "已保存当日考勤记录。";
    }

    [RelayCommand]
    private void ClearSelectedDayRecord()
    {
        _state.DeleteAttendance(SelectedDate);
        FeedbackMessage = "已清除当日打卡与请假记录。";
    }

    [RelayCommand]
    private void AddLeaveToSelectedDay()
    {
        if (!TimeInterval.TryParseOffset(EditLeaveStart, out var start) ||
            !TimeInterval.TryParseOffset(EditLeaveEnd, out var end))
        {
            FeedbackMessage = "请假时段格式无效。";
            return;
        }

        if (end <= start)
        {
            FeedbackMessage = "请假结束时间必须晚于开始时间。";
            return;
        }

        var record = _state.GetAttendance(SelectedDate) ?? new DailyAttendance { WorkDate = SelectedDate };
        record.IsFullDayLeave = false;
        record.LeaveSegments.Add(new LeaveSegment
        {
            WorkDate = SelectedDate,
            StartOffset = start,
            EndOffset = end,
            Note = EditLeaveNote.Trim()
        });
        _state.SaveAttendance(record);
        EditLeaveNote = string.Empty;
        FeedbackMessage = "已添加请假时段。";
    }

    [RelayCommand]
    private void RemoveLeaveFromSelectedDay(LeaveSegmentItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var record = _state.GetAttendance(SelectedDate);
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
            FeedbackMessage = "已删除请假时段。";
        }
    }

    [RelayCommand]
    private void OverrideDayKind(string kindName)
    {
        if (kindName == "Reset")
        {
            _state.ClearHolidayOverride(SelectedDate);
            FeedbackMessage = "已恢复默认日历类型。";
            return;
        }

        if (Enum.TryParse<DayKind>(kindName, out var kind))
        {
            _state.SetHolidayOverride(SelectedDate, kind);
            FeedbackMessage = $"已将 {SelectedDate:MM-dd} 覆盖为{HolidayCalendarService.GetDefaultKindName(kind)}。";
        }
    }
}
