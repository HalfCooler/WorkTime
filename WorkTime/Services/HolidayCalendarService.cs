using System.Globalization;
using System.Text.Json;
using WorkTime.Models;

namespace WorkTime.Services;

/// <summary>
/// 中国法定节假日（三倍工资）、双休日（含连休/调休休假）与调休补班日历服务。
/// 优先级：用户手动覆写 > 在线同步缓存 > 内置 2025/2026 节假日数据 > 默认周一至周五工作日/周六日双休。
/// </summary>
public sealed class HolidayCalendarService
{
    private static readonly ChineseLunisolarCalendar LunarCalendar = new();

    private readonly Dictionary<DateOnly, HolidayEntry> _builtInEntries;
    private readonly Dictionary<DateOnly, HolidayEntry> _syncedEntries = [];
    private readonly Dictionary<DateOnly, HolidayEntry> _userOverrides = [];

    public HolidayCalendarService()
    {
        _builtInEntries = BuildDefaultEntries();
    }

    public void LoadOverrides(IEnumerable<HolidayEntry> entries)
    {
        _syncedEntries.Clear();
        _userOverrides.Clear();

        foreach (var entry in entries)
        {
            if (entry.IsUserOverride)
            {
                _userOverrides[entry.Date] = entry;
            }
            else
            {
                _syncedEntries[entry.Date] = entry;
            }
        }
    }

    public IReadOnlyCollection<HolidayEntry> GetAllPersistedEntries()
        => _syncedEntries.Values.Concat(_userOverrides.Values).ToList();

    public void SetUserOverride(DateOnly date, DayKind kind, string name = "")
    {
        _userOverrides[date] = new HolidayEntry
        {
            Date = date,
            Kind = kind,
            Name = string.IsNullOrWhiteSpace(name) ? GetDefaultKindName(kind) : name.Trim(),
            IsUserOverride = true
        };
    }

    public void ClearUserOverride(DateOnly date)
    {
        _userOverrides.Remove(date);
    }

    public bool HasUserOverride(DateOnly date) => _userOverrides.ContainsKey(date);

    public (DayKind Kind, string Name) ResolveDay(DateOnly date)
    {
        if (_userOverrides.TryGetValue(date, out var userEntry))
        {
            return (userEntry.Kind, userEntry.Name);
        }

        if (_syncedEntries.TryGetValue(date, out var syncedEntry))
        {
            return (syncedEntry.Kind, syncedEntry.Name);
        }

        if (_builtInEntries.TryGetValue(date, out var builtIn))
        {
            return (builtIn.Kind, builtIn.Name);
        }

        var isWeekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        return isWeekend ? (DayKind.Weekend, "双休日") : (DayKind.Workday, "工作日");
    }

    public DayKind GetDayKind(DateOnly date) => ResolveDay(date).Kind;

    /// <summary>
    /// 在线拉取指定年份的中国法定节假日与调休安排：
    /// 优先使用 timor.tech（直接区分 wage=3 法定节假日与 wage=2 调休双休日），
    /// 若不可用则回退至 holiday-cn 镜像并按《全国年节及纪念日放假办法》识别法定节假日。
    /// 不会覆盖用户已手动覆写的日期。
    /// </summary>
    public async Task<IReadOnlyList<HolidayEntry>> SyncYearOnlineAsync(
        int year,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        using var ownedClient = httpClient is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(10) } : null;
        var client = httpClient ?? ownedClient!;

        List<HolidayEntry>? parsed = null;
        Exception? primaryError = null;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://timor.tech/api/holiday/year/{year}");
            req.Headers.TryAddWithoutValidation("User-Agent", "WorkTime/1.0");
            using var resp = await client.SendAsync(req, cancellationToken);
            resp.EnsureSuccessStatusCode();
            var timorJson = await resp.Content.ReadAsStringAsync(cancellationToken);
            var timorEntries = ParseTimorHolidayJson(timorJson);
            if (timorEntries.Count > 0)
            {
                parsed = timorEntries;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            primaryError = ex;
        }

        if (parsed is null)
        {
            try
            {
                var url = $"https://cdn.jsdelivr.net/gh/NateScarlet/holiday-cn@master/{year}.json";
                var json = await client.GetStringAsync(url, cancellationToken);
                parsed = ParseHolidayCnJson(json);
            }
            catch (Exception fallbackEx) when (primaryError is not null && fallbackEx is not OperationCanceledException)
            {
                throw new AggregateException("节假日在线同步失败（主备源均不可用）。", primaryError, fallbackEx);
            }
        }

        foreach (var entry in parsed)
        {
            _syncedEntries[entry.Date] = entry;
        }

        return parsed;
    }

    /// <summary>
    /// 解析 timor.tech `/api/holiday/year/{year}` JSON：
    /// - holiday=true &amp;&amp; wage=3 => StatutoryHoliday（法定节假日，三倍工资，计入计薪日）
    /// - holiday=true &amp;&amp; wage!=3 => Weekend（双休日/调休休息日，不计入计薪日）
    /// - holiday=false => Workday（调休补班，计入计薪日）
    /// </summary>
    public static List<HolidayEntry> ParseTimorHolidayJson(string json)
    {
        var result = new List<HolidayEntry>();
        using var doc = JsonDocument.Parse(json);

        if (doc.RootElement.TryGetProperty("code", out var codeProp) &&
            codeProp.ValueKind == JsonValueKind.Number &&
            codeProp.GetInt32() != 0)
        {
            return result;
        }

        if (!doc.RootElement.TryGetProperty("holiday", out var holidayObj) ||
            holidayObj.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var prop in holidayObj.EnumerateObject())
        {
            var item = prop.Value;
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (!item.TryGetProperty("date", out var dateProp) ||
                !DateOnly.TryParse(dateProp.GetString(), out var date))
            {
                continue;
            }

            var isHoliday = item.TryGetProperty("holiday", out var holidayProp) &&
                            holidayProp.ValueKind == JsonValueKind.True;
            var wage = item.TryGetProperty("wage", out var wageProp) &&
                       wageProp.ValueKind == JsonValueKind.Number
                ? wageProp.GetInt32()
                : (isHoliday ? 2 : 1);
            var name = item.TryGetProperty("name", out var nameProp)
                ? (nameProp.GetString() ?? string.Empty)
                : string.Empty;

            if (!isHoliday)
            {
                result.Add(new HolidayEntry
                {
                    Date = date,
                    Kind = DayKind.Workday,
                    Name = string.IsNullOrWhiteSpace(name) ? "调休补班" : name,
                    IsUserOverride = false
                });
            }
            else if (wage == 3)
            {
                result.Add(new HolidayEntry
                {
                    Date = date,
                    Kind = DayKind.StatutoryHoliday,
                    Name = string.IsNullOrWhiteSpace(name) ? "法定节假日" : name,
                    IsUserOverride = false
                });
            }
            else
            {
                result.Add(new HolidayEntry
                {
                    Date = date,
                    Kind = DayKind.Weekend,
                    Name = string.IsNullOrWhiteSpace(name) ? "调休休假（双休）" : $"{name}连休（双休）",
                    IsUserOverride = false
                });
            }
        }

        result.Sort((a, b) => a.Date.CompareTo(b.Date));
        return result;
    }

    /// <summary>
    /// 解析 holiday-cn 格式 JSON：
    /// isOffDay=false => Workday（调休补班）；
    /// isOffDay=true => 按国家法定节假日规则区分 StatutoryHoliday（三倍工资）与 Weekend（调休/连休双休日）。
    /// </summary>
    public static List<HolidayEntry> ParseHolidayCnJson(string json)
    {
        var result = new List<HolidayEntry>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("days", out var daysElement) ||
            daysElement.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in daysElement.EnumerateArray())
        {
            var dateStr = item.GetProperty("date").GetString();
            if (!DateOnly.TryParse(dateStr, out var date))
            {
                continue;
            }

            var isOffDay = item.GetProperty("isOffDay").GetBoolean();
            var name = item.TryGetProperty("name", out var nameProp)
                ? (nameProp.GetString() ?? string.Empty)
                : string.Empty;

            if (!isOffDay)
            {
                result.Add(new HolidayEntry
                {
                    Date = date,
                    Kind = DayKind.Workday,
                    Name = string.IsNullOrWhiteSpace(name) ? "调休补班" : $"{name}调休补班",
                    IsUserOverride = false
                });
            }
            else if (IsLegalStatutoryHoliday(date))
            {
                result.Add(new HolidayEntry
                {
                    Date = date,
                    Kind = DayKind.StatutoryHoliday,
                    Name = string.IsNullOrWhiteSpace(name) ? "法定节假日" : name,
                    IsUserOverride = false
                });
            }
            else
            {
                result.Add(new HolidayEntry
                {
                    Date = date,
                    Kind = DayKind.Weekend,
                    Name = string.IsNullOrWhiteSpace(name) ? "调休休假（双休）" : $"{name}连休（双休）",
                    IsUserOverride = false
                });
            }
        }

        return result;
    }

    /// <summary>
    /// 根据《全国年节及纪念日放假办法》（2024 年修订，2025 年起全年 13 天法定节假日；2024 年及以前 11 天）
    /// 判定某日期是否属于三倍工资法定节假日：
    /// 元旦(1/1)、春节(除夕[2025+]及初一至初三)、清明节(公历清明当日)、
    /// 劳动节(5/1 及 5/2[2025+])、端午节(五月初五)、中秋节(八月十五)、国庆节(10/1-10/3)。
    /// </summary>
    public static bool IsLegalStatutoryHoliday(DateOnly date)
    {
        // 公历固定法定节假日
        if (date.Month == 1 && date.Day == 1)
        {
            return true; // 元旦
        }

        if (date.Month == 5 && (date.Day == 1 || (date.Year >= 2025 && date.Day == 2)))
        {
            return true; // 劳动节
        }

        if (date.Month == 10 && date.Day is 1 or 2 or 3)
        {
            return true; // 国庆节
        }

        // 清明节（2000~2099 太阳黄经 15° 简化精确公式）
        if (date.Month == 4 && date.Day == GetQingmingDay(date.Year))
        {
            return true;
        }

        // 农历法定节假日（春节、端午、中秋）
        if (TryGetLunarMonthDay(date, out var lunarMonth, out var lunarDay, out var isLeapMonth))
        {
            if (!isLeapMonth)
            {
                if (lunarMonth == 1 && lunarDay is 1 or 2 or 3)
                {
                    return true; // 春节初一至初三
                }

                if (lunarMonth == 5 && lunarDay == 5)
                {
                    return true; // 端午节
                }

                if (lunarMonth == 8 && lunarDay == 15)
                {
                    return true; // 中秋节
                }
            }

            // 2025 年起农历除夕纳入法定节假日（次日为正月初一）
            if (date.Year >= 2025 &&
                TryGetLunarMonthDay(date.AddDays(1), out var nextMonth, out var nextDay, out var nextIsLeap) &&
                !nextIsLeap && nextMonth == 1 && nextDay == 1)
            {
                return true;
            }
        }

        return false;
    }

    private static int GetQingmingDay(int year)
    {
        var y = year % 100;
        var c = year >= 2000 ? 4.81 : 5.59;
        return (int)(y * 0.2422 + c) - (y / 4);
    }

    private static bool TryGetLunarMonthDay(DateOnly date, out int lunarMonth, out int lunarDay, out bool isLeapMonth)
    {
        var dt = date.ToDateTime(TimeOnly.MinValue);
        if (dt < LunarCalendar.MinSupportedDateTime || dt > LunarCalendar.MaxSupportedDateTime)
        {
            lunarMonth = 0;
            lunarDay = 0;
            isLeapMonth = false;
            return false;
        }

        var lunarYear = LunarCalendar.GetYear(dt);
        var rawMonth = LunarCalendar.GetMonth(dt);
        var leapMonth = LunarCalendar.GetLeapMonth(lunarYear);
        lunarDay = LunarCalendar.GetDayOfMonth(dt);

        if (leapMonth > 0)
        {
            if (rawMonth == leapMonth)
            {
                isLeapMonth = true;
                lunarMonth = rawMonth - 1;
            }
            else if (rawMonth > leapMonth)
            {
                isLeapMonth = false;
                lunarMonth = rawMonth - 1;
            }
            else
            {
                isLeapMonth = false;
                lunarMonth = rawMonth;
            }
        }
        else
        {
            isLeapMonth = false;
            lunarMonth = rawMonth;
        }

        return true;
    }

    public static string GetDefaultKindName(DayKind kind) => kind switch
    {
        DayKind.Workday => "工作日",
        DayKind.StatutoryHoliday => "法定节假日",
        DayKind.Weekend => "双休日",
        _ => "工作日"
    };

    public static string GetKindPayrollDescription(DayKind kind) => kind switch
    {
        DayKind.Workday => "工作日/调休补班（计入计薪日）",
        DayKind.StatutoryHoliday => "法定节假日（三倍工资，计入计薪日）",
        DayKind.Weekend => "双休日/调休休息日（不计入计薪日）",
        _ => "工作日"
    };

    private static Dictionary<DateOnly, HolidayEntry> BuildDefaultEntries()
    {
        var map = new Dictionary<DateOnly, HolidayEntry>();

        void AddRange(DateOnly start, DateOnly end, DayKind kind, string name)
        {
            for (var d = start; d <= end; d = d.AddDays(1))
            {
                map[d] = new HolidayEntry { Date = d, Kind = kind, Name = name, IsUserOverride = false };
            }
        }

        void AddDay(DateOnly date, DayKind kind, string name)
        {
            map[date] = new HolidayEntry { Date = date, Kind = kind, Name = name, IsUserOverride = false };
        }

        // ===== 2025 年国务院放假与调休安排（严格区分 13 天三倍工资法定节假日与调休/连休双休日）=====
        AddDay(new DateOnly(2025, 1, 1), DayKind.StatutoryHoliday, "元旦");

        AddDay(new DateOnly(2025, 1, 26), DayKind.Workday, "春节调休补班");
        AddDay(new DateOnly(2025, 1, 28), DayKind.StatutoryHoliday, "春节（除夕）");
        AddDay(new DateOnly(2025, 1, 29), DayKind.StatutoryHoliday, "春节（初一）");
        AddDay(new DateOnly(2025, 1, 30), DayKind.StatutoryHoliday, "春节（初二）");
        AddDay(new DateOnly(2025, 1, 31), DayKind.StatutoryHoliday, "春节（初三）");
        AddRange(new DateOnly(2025, 2, 1), new DateOnly(2025, 2, 2), DayKind.Weekend, "春节连休（双休）");
        AddRange(new DateOnly(2025, 2, 3), new DateOnly(2025, 2, 4), DayKind.Weekend, "春节调休（双休）");
        AddDay(new DateOnly(2025, 2, 8), DayKind.Workday, "春节调休补班");

        AddDay(new DateOnly(2025, 4, 4), DayKind.StatutoryHoliday, "清明节");
        AddRange(new DateOnly(2025, 4, 5), new DateOnly(2025, 4, 6), DayKind.Weekend, "清明连休（双休）");

        AddDay(new DateOnly(2025, 4, 27), DayKind.Workday, "劳动节调休补班");
        AddRange(new DateOnly(2025, 5, 1), new DateOnly(2025, 5, 2), DayKind.StatutoryHoliday, "劳动节");
        AddRange(new DateOnly(2025, 5, 3), new DateOnly(2025, 5, 4), DayKind.Weekend, "劳动节连休（双休）");
        AddDay(new DateOnly(2025, 5, 5), DayKind.Weekend, "劳动节调休（双休）");

        AddDay(new DateOnly(2025, 5, 31), DayKind.StatutoryHoliday, "端午节");
        AddDay(new DateOnly(2025, 6, 1), DayKind.Weekend, "端午连休（双休）");
        AddDay(new DateOnly(2025, 6, 2), DayKind.Weekend, "端午补休（双休）");

        AddDay(new DateOnly(2025, 9, 28), DayKind.Workday, "国庆调休补班");
        AddRange(new DateOnly(2025, 10, 1), new DateOnly(2025, 10, 3), DayKind.StatutoryHoliday, "国庆节");
        AddRange(new DateOnly(2025, 10, 4), new DateOnly(2025, 10, 5), DayKind.Weekend, "国庆连休（双休）");
        AddDay(new DateOnly(2025, 10, 6), DayKind.StatutoryHoliday, "中秋节");
        AddRange(new DateOnly(2025, 10, 7), new DateOnly(2025, 10, 8), DayKind.Weekend, "国庆调休（双休）");
        AddDay(new DateOnly(2025, 10, 11), DayKind.Workday, "国庆调休补班");

        // ===== 2026 年国务院放假与调休安排（严格区分 13 天三倍工资法定节假日与调休/连休双休日）=====
        AddDay(new DateOnly(2026, 1, 1), DayKind.StatutoryHoliday, "元旦");
        AddDay(new DateOnly(2026, 1, 2), DayKind.Weekend, "元旦调休（双休）");
        AddDay(new DateOnly(2026, 1, 3), DayKind.Weekend, "元旦连休（双休）");
        AddDay(new DateOnly(2026, 1, 4), DayKind.Workday, "元旦调休补班");

        AddDay(new DateOnly(2026, 2, 14), DayKind.Workday, "春节调休补班");
        AddDay(new DateOnly(2026, 2, 15), DayKind.Weekend, "春节连休（双休）");
        AddDay(new DateOnly(2026, 2, 16), DayKind.StatutoryHoliday, "春节（除夕）");
        AddDay(new DateOnly(2026, 2, 17), DayKind.StatutoryHoliday, "春节（初一）");
        AddDay(new DateOnly(2026, 2, 18), DayKind.StatutoryHoliday, "春节（初二）");
        AddDay(new DateOnly(2026, 2, 19), DayKind.StatutoryHoliday, "春节（初三）");
        AddDay(new DateOnly(2026, 2, 20), DayKind.Weekend, "春节调休（双休）");
        AddRange(new DateOnly(2026, 2, 21), new DateOnly(2026, 2, 22), DayKind.Weekend, "春节连休（双休）");
        AddDay(new DateOnly(2026, 2, 23), DayKind.Weekend, "春节调休（双休）");
        AddDay(new DateOnly(2026, 2, 28), DayKind.Workday, "春节调休补班");

        AddDay(new DateOnly(2026, 4, 4), DayKind.Weekend, "清明连休（双休）");
        AddDay(new DateOnly(2026, 4, 5), DayKind.StatutoryHoliday, "清明节");
        AddDay(new DateOnly(2026, 4, 6), DayKind.Weekend, "清明补休（双休）");

        AddRange(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 2), DayKind.StatutoryHoliday, "劳动节");
        AddDay(new DateOnly(2026, 5, 3), DayKind.Weekend, "劳动节连休（双休）");
        AddDay(new DateOnly(2026, 5, 4), DayKind.Weekend, "劳动节补休（双休）");
        AddDay(new DateOnly(2026, 5, 5), DayKind.Weekend, "劳动节调休（双休）");
        AddDay(new DateOnly(2026, 5, 9), DayKind.Workday, "劳动节调休补班");

        AddDay(new DateOnly(2026, 6, 19), DayKind.StatutoryHoliday, "端午节");
        AddRange(new DateOnly(2026, 6, 20), new DateOnly(2026, 6, 21), DayKind.Weekend, "端午连休（双休）");

        AddDay(new DateOnly(2026, 9, 20), DayKind.Workday, "国庆调休补班");
        AddDay(new DateOnly(2026, 9, 25), DayKind.StatutoryHoliday, "中秋节");
        AddRange(new DateOnly(2026, 9, 26), new DateOnly(2026, 9, 27), DayKind.Weekend, "中秋连休（双休）");

        AddRange(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 3), DayKind.StatutoryHoliday, "国庆节");
        AddDay(new DateOnly(2026, 10, 4), DayKind.Weekend, "国庆连休（双休）");
        AddDay(new DateOnly(2026, 10, 5), DayKind.Weekend, "国庆补休（双休）");
        AddRange(new DateOnly(2026, 10, 6), new DateOnly(2026, 10, 7), DayKind.Weekend, "国庆调休（双休）");
        AddDay(new DateOnly(2026, 10, 10), DayKind.Workday, "国庆调休补班");

        return map;
    }
}
