namespace WorkTime.Models;

/// <summary>
/// 单日考勤异常类型（可组合）。
/// </summary>
[Flags]
public enum AnomalyFlags
{
    None = 0,

    /// <summary>9:00 后上班且核心工时未被请假覆盖。</summary>
    Late = 1 << 0,

    /// <summary>17:30 前下班且核心工时未被请假覆盖。</summary>
    EarlyLeave = 1 << 1,

    /// <summary>工作日缺卡（未打卡或仅打单次卡）。</summary>
    MissingPunch = 1 << 2,

    /// <summary>非全天请假（需在公司系统处理流程，处理后按正常请假计）。</summary>
    PartialLeave = 1 << 3
}
