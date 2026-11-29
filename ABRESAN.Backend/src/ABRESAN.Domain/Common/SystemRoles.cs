namespace ABRESAN.Domain.Common;

/// <summary>
/// Authoritative organizational roles for ABRESAN Factory Management Backend.
/// </summary>
public static class SystemRoles
{
    /// <summary>
    /// مدیر کل — Exactly up to 3 independent accounts permitted in the organization.
    /// </summary>
    public const string GeneralManager = "GeneralManager";

    /// <summary>
    /// سرپرست — Scoped strictly to own Department or WorkGroup.
    /// </summary>
    public const string Supervisor = "Supervisor";

    /// <summary>
    /// منابع انسانی — Personnel file management and authorized HR reports; no technical server settings.
    /// </summary>
    public const string HumanResources = "HumanResources";

    /// <summary>
    /// حسابداری — Strictly read-only access to attendance/leave/mission/shift/overtime reports.
    /// </summary>
    public const string Accounting = "Accounting";

    /// <summary>
    /// کارمند — Self-service access strictly limited to own records.
    /// </summary>
    public const string Employee = "Employee";

    /// <summary>
    /// Business invariant: Maximum number of active independent General Manager accounts.
    /// </summary>
    public const int MaxGeneralManagers = 3;

    public static readonly IReadOnlyList<RoleDefinition> All =
    [
        new(GeneralManager, "مدیر کل", "دسترسی کامل مدیریتی؛ حداکثر سه حساب مستقل بدون اشتراک‌گذاری."),
        new(Supervisor, "سرپرست", "دسترسی محدود به واحد یا گروه کاری خود و ثبت موقت تردد برای تأیید مدیر کل."),
        new(HumanResources, "منابع انسانی", "مدیریت پرونده پرسنلی، ساختار سازمانی و گزارش‌های مجاز بدون دسترسی فنی سرور."),
        new(Accounting, "حسابداری", "دسترسی صرفاً خواندنی به گزارش‌های تردد، غیبت، مرخصی، مأموریت، شب‌کاری و جمعه‌کاری."),
        new(Employee, "کارمند", "دسترسی صرفاً به اطلاعات، تردد، شیفت، مرخصی، جرایم و پاداش‌های شخصی خود.")
    ];
}

public sealed record RoleDefinition(string Code, string NameFa, string Description);
