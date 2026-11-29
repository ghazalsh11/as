namespace ABRESAN.Domain.Common;

public enum ModuleImplementationState
{
    Operational = 1,
    FoundationReady = 2,
    PlannedBoundary = 3
}

public sealed record SystemModuleDescriptor(
    int Order,
    string Code,
    string TitleEn,
    string TitleFa,
    ModuleImplementationState State,
    string ScopeNotesFa);

/// <summary>
/// Explicit, transparent registry of all 19 ABRESAN core modules.
/// Prevents unfinished modules from being misrepresented as operational.
/// </summary>
public static class ModuleRegistry
{
    public static readonly IReadOnlyList<SystemModuleDescriptor> All =
    [
        new(1, "IAM", "Identity & Access Management", "احراز هویت، نقش‌ها، مجوزها و نشست‌ها", ModuleImplementationState.Operational,
            "پیاده‌سازی کامل در نسخه اولیه: ورود امن، JWT، Refresh Token، لغو نشست، قفل حساب، Bootstrap سه مدیر کل، دعوت‌نامه و قرارداد OTP."),
        new(2, "EMP", "Employee Management", "مدیریت پرونده کارکنان", ModuleImplementationState.Operational,
            "پیاده‌سازی کامل پایه: پرونده پرسنلی، شماره پرسنلی یکتا، محدودیت دسترسی بر اساس نقش/واحد، قطع همکاری بدون حذف سابقه و تاریخچه وضعیت."),
        new(3, "ORG", "Organizational Structure", "ساختار سازمانی", ModuleImplementationState.Operational,
            "پیاده‌سازی کامل پایه: واحدها (Departments)، گروه‌های کاری (WorkGroups) و سمت‌ها (Positions)."),
        new(4, "ATT", "Attendance", "حضور و غیاب و ثبت تردد", ModuleImplementationState.Operational,
            "عملیاتی: ورود و خروج با زمان سرور (UTC + نمایش ایران)، محدودیت شبکه کارخانه، همگام‌سازی آفلاین بدون تکرار، تشخیص تردد ناقص، درخواست اصلاح و تأیید یکی از ۳ مدیر کل، ثبت موقت سرپرست و Audit کامل. اتصال به شیفت و سخت‌افزار بیومتریک خارجی آماده اما فاقد سرویس جعلی است."),
        new(5, "SHF", "Shift Management", "مدیریت شیفت‌ها", ModuleImplementationState.PlannedBoundary,
            "مرز ماژول و قرارداد توسعه تعریف شده است؛ جدول‌ها و منطق اجرایی در Migration مستقل ماژول شیفت اضافه می‌شود."),
        new(6, "LVM", "Leave & Mission", "مرخصی و مأموریت", ModuleImplementationState.PlannedBoundary,
            "مرز ماژول تعریف شده است؛ فاقد Endpoint عملیاتی در نسخه اولیه."),
        new(7, "OTS", "Overtime & Shortage", "اضافه‌کاری و کسری کار", ModuleImplementationState.PlannedBoundary,
            "مرز ماژول تعریف شده است؛ وابسته به تکمیل ماژول‌های Attendance و Shift."),
        new(8, "DSC", "Discipline & Penalties", "انضباط و جرایم", ModuleImplementationState.PlannedBoundary,
            "مرز ماژول تعریف شده است؛ فاقد Endpoint عملیاتی در نسخه اولیه."),
        new(9, "RWD", "Rewards", "پاداش‌ها", ModuleImplementationState.PlannedBoundary,
            "مرز ماژول تعریف شده است؛ فاقد Endpoint عملیاتی در نسخه اولیه."),
        new(10, "APL", "Penalty Appeals", "اعتراض به جرایم", ModuleImplementationState.PlannedBoundary,
            "مرز ماژول تعریف شده است؛ وابسته به تکمیل ماژول انضباط."),
        new(11, "FAC", "Factory & Workshops", "کارخانه و سالن‌ها", ModuleImplementationState.PlannedBoundary,
            "مرز ماژول تعریف شده است؛ فاقد Endpoint عملیاتی در نسخه اولیه."),
        new(12, "MCH", "Machinery & Equipment", "ماشین‌آلات و تجهیزات", ModuleImplementationState.PlannedBoundary,
            "مرز ماژول تعریف شده است؛ فاقد Endpoint عملیاتی در نسخه اولیه."),
        new(13, "OPA", "Operator Assignment", "تخصیص اپراتور به دستگاه", ModuleImplementationState.PlannedBoundary,
            "مرز ماژول تعریف شده است؛ وابسته به ماژول‌های کارخانه و ماشین‌آلات."),
        new(14, "WSN", "Work Sessions", "نوبت‌های کاری روی دستگاه", ModuleImplementationState.PlannedBoundary,
            "مرز ماژول تعریف شده است؛ وابسته به ماژول‌های تردد و ماشین‌آلات."),
        new(15, "NTF", "Notifications", "اعلان‌ها و پیامک", ModuleImplementationState.FoundationReady,
            "قرارداد IOtpProvider آماده شده است؛ سرویس پیامکی واقعی متصل نیست و وضعیت NotConfigured گزارش می‌شود."),
        new(16, "RPT", "Reports", "گزارش‌گیری", ModuleImplementationState.PlannedBoundary,
            "مجوزهای تفکیکی حسابداری و منابع انسانی تعریف شده است؛ گزارش‌های تجمیعی پس از ماژول Attendance پیاده‌سازی می‌شوند."),
        new(17, "AUD", "Audit Logs", "ثبت رویدادها و ممیزی امنیتی", ModuleImplementationState.Operational,
            "پیاده‌سازی کامل و تغییرناپذیر (Append-Only): ثبت عملیات حساس، پاکسازی داده‌های محرمانه و جلوگیری از ویرایش/حذف."),
        new(18, "BKP", "Backup & Recovery", "پشتیبان‌گیری و بازیابی", ModuleImplementationState.PlannedBoundary,
            "دستورالعمل عملیاتی PostgreSQL در مستندات استقرار ویندوز ارائه شده؛ ماژول خودکار درون‌برنامه‌ای در فاز آتی."),
        new(19, "SET", "System Settings", "تنظیمات سیستم", ModuleImplementationState.Operational,
            "پیاده‌سازی کامل با دسترسی انحصاری مدیر کل و مخفی‌سازی مقادیر محرمانه در خروجی و Audit Log.")
    ];
}
