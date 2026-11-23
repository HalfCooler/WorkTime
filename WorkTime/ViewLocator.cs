using Avalonia.Controls;
using Avalonia.Controls.Templates;
using WorkTime.ViewModels;
using WorkTime.Views;

namespace WorkTime;

/// <summary>
/// AOT 与移动端安全的显式视图定位器（无反射）。
/// </summary>
public sealed class ViewLocator : IDataTemplate
{
    public Control? Build(object? param) => param switch
    {
        TodayViewModel => new TodayView(),
        CalendarViewModel => new CalendarView(),
        StatsViewModel => new StatsView(),
        ProfileViewModel => new ProfileView(),
        MainViewModel => new MainView(),
        null => null,
        _ => new TextBlock { Text = "未注册视图: " + param.GetType().Name }
    };

    public bool Match(object? data) => data is ViewModelBase;
}
