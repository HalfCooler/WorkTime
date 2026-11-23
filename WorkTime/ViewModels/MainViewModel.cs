using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WorkTime.Services;

namespace WorkTime.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly AppStateService _state;

    public TodayViewModel TodayPage { get; }
    public CalendarViewModel CalendarPage { get; }
    public StatsViewModel StatsPage { get; }
    public ProfileViewModel ProfilePage { get; }

    [ObservableProperty] private bool _isPaneOpen;
    [ObservableProperty] private int _selectedNavIndex;
    [ObservableProperty] private ViewModelBase _currentPage;
    [ObservableProperty] private string _currentPageTitle = "今日打卡";
    [ObservableProperty] private string _anomalyBadgeText = string.Empty;
    [ObservableProperty] private bool _hasAnomalyBadge;

    public MainViewModel() : this(new AppStateService())
    {
    }

    public MainViewModel(AppStateService state)
    {
        _state = state;
        TodayPage = new TodayViewModel(state);
        CalendarPage = new CalendarViewModel(state);
        StatsPage = new StatsViewModel(state);
        ProfilePage = new ProfileViewModel(state);

        _currentPage = TodayPage;
        _state.DataChanged += UpdateSidebarBadge;
        UpdateSidebarBadge();
    }

    private void UpdateSidebarBadge()
    {
        var today = _state.GetCurrentWorkDate();
        var records = _state.GetMonthRecords(today.Year, today.Month);
        var summary = _state.Calculator.CalculateMonthSummary(_state.Profile, today.Year, today.Month, records, today);
        HasAnomalyBadge = summary.PendingAnomalyCount > 0;
        AnomalyBadgeText = summary.PendingAnomalyCount > 0 ? $"{summary.PendingAnomalyCount} 项异常" : string.Empty;
    }

    [RelayCommand]
    private void TogglePane() => IsPaneOpen = !IsPaneOpen;

    [RelayCommand]
    private void NavigateTo(string target)
    {
        switch (target)
        {
            case "Today":
                SelectedNavIndex = 0;
                CurrentPage = TodayPage;
                CurrentPageTitle = "今日打卡";
                TodayPage.Refresh();
                break;
            case "Calendar":
                SelectedNavIndex = 1;
                CurrentPage = CalendarPage;
                CurrentPageTitle = "考勤日历";
                CalendarPage.Refresh();
                break;
            case "Stats":
                SelectedNavIndex = 2;
                CurrentPage = StatsPage;
                CurrentPageTitle = "工时与报酬";
                StatsPage.Refresh();
                break;
            case "Profile":
                SelectedNavIndex = 3;
                CurrentPage = ProfilePage;
                CurrentPageTitle = "个人档案与数据";
                break;
        }

        IsPaneOpen = false;
    }
}
