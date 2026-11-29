# معماری سامانه — ABRESAN Factory Management Backend

## الگوی معماری: Modular Monolith

برای جلوگیری از پیچیدگی غیرضروری، سربار شبکه‌ای و مشکلات تراکنش توزیع‌شده در سرور داخلی کارخانه، سامانه به صورت **Modular Monolith** (یکپارچه اما با مرزهای ماژولار شفاف) در ۵ پروژه مستقل طراحی شده است:

```text
ABRESAN.Backend/
├── src/
│   ├── ABRESAN.Domain/           # موجودیت‌ها، قوانین کسب‌وکار، نقش‌ها، مجوزها، قراردادها و مرز ماژول‌ها
│   ├── ABRESAN.Application/      # سرویس‌های کاربردی (Use Cases)، DTOهای مستقل، اعتبارسنجی FluentValidation
│   ├── ABRESAN.Infrastructure/   # EF Core + PostgreSQL (Npgsql)، Migrationها، PBKDF2، JWT، Network Policy، Audit
│   └── ABRESAN.Api/              # Controllerهای /api/v1/، Middlewareها، Rate Limiting، Swagger، Windows Service
└── tests/
    └── ABRESAN.Tests/            # تست‌های یکپارچه و واحد با xUnit و Testcontainers (PostgreSQL مستقل)
```

---

## جهت وابستگی لایه‌ها

- **ABRESAN.Domain:** به هیچ لایه یا پکیج خارجی وابسته نیست؛ شامل `BaseEntity`، `SystemRoles`، `SystemPermissions`، `ModuleRegistry`، موجودیت‌ها و قراردادهای `IOtpProvider`، `INetworkAccessPolicy`، `IDateTimeProvider` و `IIdempotencyStore` است.
- **ABRESAN.Application:** تنها به `Domain` وابسته است. تمام DTOها در این لایه تعریف شده‌اند تا هیچ Entity دیتابیس مستقیماً از API برگردانده نشود.
- **ABRESAN.Infrastructure:** قراردادهای `Domain` و `Application` را با PostgreSQL/Npgsql و کتابخانه‌های امنیتی بومی `.NET 10` پیاده‌سازی می‌کند.
- **ABRESAN.Api:** نقطه ورود HTTP/REST، مدیریت احراز هویت JWT، مجوزهای پویا (`[RequirePermission]`)، مدیریت خطا با `ProblemDetails` و مستندات OpenAPI است.

---

## قواعد زمان، تقویم و استقلال از گوشی کاربر

1. **ذخیره‌سازی زمان (UTC):** تمام فیلدهای زمانی دیتابیس (`timestamp with time zone`) منحصراً بر اساس `DateTimeOffset.UtcNow` سرور (`IDateTimeProvider`) ثبت می‌شوند.
2. **عدم اعتماد به ساعت گوشی:** زمان عملیات حساس (ورود، تغییر وضعیت، قطع همکاری و در آینده ثبت تردد) صرفاً توسط سرور تعیین می‌شود.
3. **منطقه زمانی نمایش و تاریخ شمسی:** مقدار منطقه زمانی استاندارد سامانه (`Asia/Tehran`) در پاسخ `/api/v1/system/overview` اعلام می‌شود و تبدیل تاریخ میلادی (UTC) به شمسی در لایه نمایش اپلیکیشن‌های اندروید و پنل انجام می‌پذیرد.

---

## نقشه توسعه آینده ۱۹ ماژول بدون تخریب هسته

هر ماژول آینده (مانند `Attendance`، `Shift Management`، `Machinery & Equipment` و ...) به عنوان یک برش عمودی (Vertical Slice) اضافه می‌شود:
- موجودیت‌ها و قوانین جدید در `ABRESAN.Domain` اضافه می‌شوند و قرارداد مرز خود را از `IAbresanModuleBoundary` پیاده‌سازی می‌کنند.
- جدول‌های جدید هر ماژول در یک **EF Core Migration نسخه‌بندی‌شده جدید** افزوده می‌شوند بدون آنکه ساختار جداول `users`، `employees` یا `audit_logs` تخریب شود.
- کنترلرهای جدید زیر مسیر `/api/v1/{module}` و با مجوزهای تعریف‌شده در `SystemPermissions` اضافه می‌شوند.
- اپلیکیشن کارکنان و اپلیکیشن مدیران هر دو به همین API متصل می‌شوند و تفکیک دسترسی کاملاً در سمت سرور اعمال می‌گردد.
