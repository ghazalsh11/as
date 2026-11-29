namespace ABRESAN.Domain.Common;

/// <summary>
/// Fine-grained backend-enforced permissions mapped to roles.
/// UI button visibility is never considered access control.
/// </summary>
public static class SystemPermissions
{
    // Identity & User Management
    public const string UsersRead = "users.read";
    public const string UsersManage = "users.manage";
    public const string UsersAssignRoles = "users.assign_roles";
    public const string SessionsManageAny = "sessions.manage_any";
    public const string InvitationsCreate = "invitations.create";
    public const string InvitationsRead = "invitations.read";
    public const string InvitationsRevoke = "invitations.revoke";

    // Employee Management
    public const string EmployeesReadAll = "employees.read_all";
    public const string EmployeesReadDepartment = "employees.read_department";
    public const string EmployeesReadSelf = "employees.read_self";
    public const string EmployeesCreate = "employees.create";
    public const string EmployeesUpdate = "employees.update";
    public const string EmployeesTerminate = "employees.terminate";

    // Organizational Structure
    public const string OrganizationRead = "organization.read";
    public const string OrganizationManage = "organization.manage";

    // Audit Logs (Strictly Read-Only; mutation/deletion permissions intentionally DO NOT EXIST)
    public const string AuditLogsReadAll = "audit_logs.read_all";
    public const string AuditLogsReadUnit = "audit_logs.read_unit";

    // System Technical Settings (General Manager ONLY)
    public const string SystemSettingsRead = "system_settings.read";
    public const string SystemSettingsManage = "system_settings.manage";

    // Attendance Module (Operational)
    public const string AttendanceCheckInOut = "attendance.check_in_out";
    public const string AttendanceRequestCorrection = "attendance.request_correction";
    public const string AttendanceReadSelf = "attendance.read_self";
    public const string AttendanceReadUnit = "attendance.read_unit";
    public const string AttendanceReadReports = "attendance.read_reports";
    public const string AttendanceRegisterTemporary = "attendance.register_temporary";
    public const string AttendanceApprove = "attendance.approve";
    public const string AttendanceDevicesManage = "attendance.devices.manage";

    // Reserved Permissions for Upcoming Operational Modules (Architecture Boundary)
    public const string ReportsAccountingRead = "reports.accounting.read";
    public const string ReportsHrRead = "reports.hr.read";

    public static readonly IReadOnlyList<PermissionDefinition> All =
    [
        new(UsersRead, "Identity", "مشاهده کاربران"),
        new(UsersManage, "Identity", "مدیریت وضعیت و قفل حساب کاربران"),
        new(UsersAssignRoles, "Identity", "تخصیص و تغییر نقش کاربران"),
        new(SessionsManageAny, "Identity", "لغو نشست‌های فعال سایر کاربران"),
        new(InvitationsCreate, "Identity", "صدور دعوت‌نامه ثبت‌نام کنترل‌شده"),
        new(InvitationsRead, "Identity", "مشاهده دعوت‌نامه‌ها"),
        new(InvitationsRevoke, "Identity", "ابطال دعوت‌نامه"),

        new(EmployeesReadAll, "Employees", "مشاهده پرونده تمام کارکنان"),
        new(EmployeesReadDepartment, "Employees", "مشاهده کارکنان واحد یا گروه کاری خود"),
        new(EmployeesReadSelf, "Employees", "مشاهده پرونده پرسنلی خود"),
        new(EmployeesCreate, "Employees", "ایجاد پرونده پرسنلی جدید"),
        new(EmployeesUpdate, "Employees", "ویرایش اطلاعات پرسنلی"),
        new(EmployeesTerminate, "Employees", "ثبت قطع همکاری (غیرفعالسازی بدون حذف سابقه)"),

        new(OrganizationRead, "Organization", "مشاهده واحدها، گروه‌های کاری و سمت‌ها"),
        new(OrganizationManage, "Organization", "مدیریت ساختار سازمانی"),

        new(AuditLogsReadAll, "Audit", "مشاهده کامل گزارش ممیزی و رویدادهای امنیتی"),
        new(AuditLogsReadUnit, "Audit", "مشاهده رویدادهای مرتبط با واحد خود"),

        new(SystemSettingsRead, "System", "مشاهده تنظیمات فنی و سیاست‌های سرور"),
        new(SystemSettingsManage, "System", "ویرایش تنظیمات فنی و امنیتی سرور"),

        new(AttendanceCheckInOut, "Attendance", "ثبت ورود و خروج شخصی و همگام‌سازی آفلاین"),
        new(AttendanceRequestCorrection, "Attendance", "ثبت درخواست اصلاح تردد شخصی"),
        new(AttendanceReadSelf, "Attendance", "مشاهده ترددهای شخصی"),
        new(AttendanceReadUnit, "Attendance", "مشاهده ترددها و ترددهای ناقص کارکنان واحد خود"),
        new(AttendanceReadReports, "Attendance", "مشاهده فهرست و وضعیت ترددهای کل سازمان"),
        new(AttendanceRegisterTemporary, "Attendance", "ثبت موقت تردد اضطراری با دلیل برای تأیید مدیر کل"),
        new(AttendanceApprove, "Attendance", "تأیید یا رد ترددهای موقت، اصلاحات و تعیین تکلیف تردد ناقص"),
        new(AttendanceDevicesManage, "Attendance", "مدیریت و ثبت دستگاه‌های مجاز حضور و غیاب"),
        new(ReportsAccountingRead, "Reports", "مشاهده گزارش‌های مالی/حسابداری حضور و غیاب (ماژول آتی)"),
        new(ReportsHrRead, "Reports", "مشاهده گزارش‌های منابع انسانی (ماژول آتی)")
    ];

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> RolePermissionMatrix =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [SystemRoles.GeneralManager] = All.Select(p => p.Code).ToArray(),
            [SystemRoles.Supervisor] =
            [
                EmployeesReadDepartment,
                EmployeesReadSelf,
                OrganizationRead,
                AuditLogsReadUnit,
                AttendanceCheckInOut,
                AttendanceRequestCorrection,
                AttendanceReadSelf,
                AttendanceReadUnit,
                AttendanceRegisterTemporary
            ],
            [SystemRoles.HumanResources] =
            [
                UsersRead,
                InvitationsCreate,
                InvitationsRead,
                InvitationsRevoke,
                EmployeesReadAll,
                EmployeesReadSelf,
                EmployeesCreate,
                EmployeesUpdate,
                EmployeesTerminate,
                OrganizationRead,
                OrganizationManage,
                AttendanceCheckInOut,
                AttendanceRequestCorrection,
                AttendanceReadSelf,
                AttendanceReadReports,
                ReportsHrRead
            ],
            [SystemRoles.Accounting] =
            [
                EmployeesReadAll,
                EmployeesReadSelf,
                OrganizationRead,
                AttendanceCheckInOut,
                AttendanceRequestCorrection,
                AttendanceReadSelf,
                AttendanceReadReports,
                ReportsAccountingRead
            ],
            [SystemRoles.Employee] =
            [
                EmployeesReadSelf,
                AttendanceCheckInOut,
                AttendanceRequestCorrection,
                AttendanceReadSelf
            ]
        };
}

public sealed record PermissionDefinition(string Code, string Module, string NameFa);
