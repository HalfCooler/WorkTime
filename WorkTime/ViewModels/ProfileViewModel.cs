using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WorkTime.Models;
using WorkTime.Services;

namespace WorkTime.ViewModels;

public partial class ProfileViewModel : ViewModelBase
{
    private readonly AppStateService _state;

    [ObservableProperty] private string _hireDateInput = string.Empty;
    [ObservableProperty] private string _payStartDateInput = string.Empty;
    [ObservableProperty] private bool _hasLeaveDate;
    [ObservableProperty] private string _leaveDateInput = string.Empty;
    [ObservableProperty] private string _monthlyAllowanceInput = string.Empty;
    [ObservableProperty] private string _housingSubsidyInput = string.Empty;
    [ObservableProperty] private string _totalBasePreview = string.Empty;
    [ObservableProperty] private string _profileStatusMessage = string.Empty;

    [ObservableProperty] private string _syncYearInput = DateTime.Today.Year.ToString();
    [ObservableProperty] private bool _isSyncingHolidays;
    [ObservableProperty] private string _holidaySyncStatus = "已内置 2025、2026 年中国法定节假日（仅三倍工资日）、双休日/调休连休与补班安排。";

    [ObservableProperty] private string _backupJsonText = string.Empty;
    [ObservableProperty] private string _backupStatusMessage = string.Empty;
    [ObservableProperty] private string _databasePathDisplay = string.Empty;

    public ProfileViewModel(AppStateService state)
    {
        _state = state;
        _databasePathDisplay = _state.Database.DatabasePath;
        _state.DataChanged += LoadFromState;
        LoadFromState();
    }

    private void LoadFromState()
    {
        var p = _state.Profile;
        HireDateInput = p.HireDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        PayStartDateInput = p.PayStartDate.HasValue
            ? p.PayStartDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : string.Empty;
        HasLeaveDate = p.LeaveDate.HasValue;
        LeaveDateInput = p.LeaveDate.HasValue
            ? p.LeaveDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : string.Empty;
        MonthlyAllowanceInput = p.MonthlyAllowance.ToString("0.##", CultureInfo.InvariantCulture);
        HousingSubsidyInput = p.HousingSubsidy.ToString("0.##", CultureInfo.InvariantCulture);
        TotalBasePreview = $"月度薪酬基数：¥ {p.TotalMonthlyBase:N2}";
    }

    [RelayCommand]
    private void SaveProfile()
    {
        if (!DateOnly.TryParseExact(HireDateInput.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var hireDate))
        {
            ProfileStatusMessage = "入职日期格式无效，请使用 YYYY-MM-DD（如 2026-11-10）。";
            return;
        }

        DateOnly? payStartDate = null;
        if (!string.IsNullOrWhiteSpace(PayStartDateInput))
        {
            if (!DateOnly.TryParseExact(PayStartDateInput.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedPayStart))
            {
                ProfileStatusMessage = "起薪日期格式无效，请使用 YYYY-MM-DD（留空则默认同入职日期）。";
                return;
            }

            if (parsedPayStart < hireDate)
            {
                ProfileStatusMessage = "起薪日期不能早于入职日期。";
                return;
            }

            payStartDate = parsedPayStart;
        }

        DateOnly? leaveDate = null;
        if (HasLeaveDate && !string.IsNullOrWhiteSpace(LeaveDateInput))
        {
            if (!DateOnly.TryParseExact(LeaveDateInput.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedLeave))
            {
                ProfileStatusMessage = "离职日期格式无效，请使用 YYYY-MM-DD。";
                return;
            }

            if (parsedLeave < hireDate)
            {
                ProfileStatusMessage = "离职日期不能早于入职日期。";
                return;
            }

            if (payStartDate.HasValue && parsedLeave < payStartDate.Value)
            {
                ProfileStatusMessage = "离职日期不能早于起薪日期。";
                return;
            }

            leaveDate = parsedLeave;
        }

        if (!decimal.TryParse(MonthlyAllowanceInput.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var allowance) || allowance < 0)
        {
            ProfileStatusMessage = "实习津贴必须是大于等于 0 的数字。";
            return;
        }

        if (!decimal.TryParse(HousingSubsidyInput.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var subsidy) || subsidy < 0)
        {
            ProfileStatusMessage = "住房补贴必须是大于等于 0 的数字。";
            return;
        }

        var effectivePayStart = payStartDate ?? hireDate;
        _state.SaveProfile(new InternProfile
        {
            Id = 1,
            HireDate = hireDate,
            PayStartDate = payStartDate,
            LeaveDate = leaveDate,
            MonthlyAllowance = allowance,
            HousingSubsidy = subsidy,
            RuleConfig = _state.Profile.RuleConfig
        });

        ProfileStatusMessage = $"档案已保存（入职：{hireDate:yyyy-MM-dd}，起薪：{effectivePayStart:yyyy-MM-dd}，月基数：¥ {allowance + subsidy:N2}）。";
    }

    [RelayCommand]
    private async Task SyncHolidaysAsync()
    {
        if (!int.TryParse(SyncYearInput.Trim(), out var year) || year is < 2020 or > 2050)
        {
            HolidaySyncStatus = "请输入有效年份（如 2026 或 2027）。";
            return;
        }

        IsSyncingHolidays = true;
        HolidaySyncStatus = $"正在联网同步 {year} 年节假日日历...";
        try
        {
            var count = await _state.SyncHolidaysOnlineAsync(year);
            HolidaySyncStatus = $"已成功同步 {year} 年节假日与调休记录 {count} 条（手动覆写项已保留）。";
        }
        catch (Exception ex)
        {
            HolidaySyncStatus = $"同步失败（可离线使用内置日历或手动覆写）：{ex.Message}";
        }
        finally
        {
            IsSyncingHolidays = false;
        }
    }

    [RelayCommand]
    private void ExportBackup()
    {
        try
        {
            var json = _state.ExportBackupJson();
            BackupJsonText = json;

            var dir = DataExportService.GetDefaultBackupDirectory();
            var fileName = $"worktime_backup_{DateTime.Now:yyyyMMdd_HHmmss}.json";
            var fullPath = Path.Combine(dir, fileName);
            File.WriteAllText(fullPath, json);

            BackupStatusMessage = $"已导出备份至：{fullPath}";
        }
        catch (Exception ex)
        {
            BackupStatusMessage = $"导出失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void ImportBackupFromText()
    {
        if (string.IsNullOrWhiteSpace(BackupJsonText))
        {
            BackupStatusMessage = "请先在下方文本框粘贴备份 JSON 内容，或先点击“读取最新备份文件”。";
            return;
        }

        try
        {
            _state.ImportBackupJson(BackupJsonText);
            BackupStatusMessage = "已成功从 JSON 恢复全部档案、考勤与节假日数据！";
        }
        catch (Exception ex)
        {
            BackupStatusMessage = $"导入失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void LoadLatestBackupFile()
    {
        try
        {
            var dir = DataExportService.GetDefaultBackupDirectory();
            var latest = Directory.GetFiles(dir, "worktime_backup_*.json")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();

            if (latest is null)
            {
                BackupStatusMessage = $"在 {dir} 中未找到备份文件。";
                return;
            }

            BackupJsonText = File.ReadAllText(latest);
            BackupStatusMessage = $"已加载最新备份文件内容（{Path.GetFileName(latest)}），确认无误后点击“导入覆盖当前数据”。";
        }
        catch (Exception ex)
        {
            BackupStatusMessage = $"读取备份文件失败：{ex.Message}";
        }
    }
}
