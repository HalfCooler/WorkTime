namespace WorkTime.Models;

/// <summary>
/// 个人实习生档案（单人使用，持久化为单条配置记录）。
/// </summary>
public class InternProfile
{
    public int Id { get; set; } = 1;

    /// <summary>入职日期（入职当天由公司统一维护为全天外出公干，免打卡且不欠工时；入职前不计工时也不计法定节假日带薪）。</summary>
    public DateOnly HireDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    /// <summary>起薪日期（可选；留空默认同入职日期。入职后、起薪日前不计薪，起薪日及之后正常计薪）。</summary>
    public DateOnly? PayStartDate { get; set; }

    /// <summary>生效的起薪日期（未单独设置时默认等于入职日期）。</summary>
    public DateOnly EffectivePayStartDate => PayStartDate ?? HireDate;

    /// <summary>离职日期（可选；设置后离职日之后不再计入出勤和工时）。</summary>
    public DateOnly? LeaveDate { get; set; }

    /// <summary>实习津贴（合同月薪税前，单位：CNY）。</summary>
    public decimal MonthlyAllowance { get; set; } = 9000m;

    /// <summary>住房补贴（仅异地实习，单位：CNY）。</summary>
    public decimal HousingSubsidy { get; set; } = 0m;

    /// <summary>可配置考勤规则（弹性工时、核心工时、休息时段、迟到宽限与有效打卡日窗口）。</summary>
    public AttendanceRuleConfig RuleConfig { get; set; } = AttendanceRuleConfig.CreateDefault();

    /// <summary>月度总薪酬基数 = 实习津贴 + 住房补贴。</summary>
    public decimal TotalMonthlyBase => MonthlyAllowance + HousingSubsidy;

    public bool IsActiveOn(DateOnly date)
    {
        if (date < HireDate)
        {
            return false;
        }

        if (LeaveDate.HasValue && date > LeaveDate.Value)
        {
            return false;
        }

        return true;
    }
}
