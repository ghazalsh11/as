# زیرساخت مرکزی Backend سامانه مدیریت کارخانه گروه آبرسان (ABRESAN)

این مخزن شامل سورس کد مستقل، ماژولار و قابل استقرار **ABRESAN Factory Management Backend** مبتنی بر **ASP.NET Core Web API (.NET 10 LTS)**، **PostgreSQL** و **Entity Framework Core (Npgsql)** است. این سامانه به عنوان هسته مرکزی مشترک برای دو اپلیکیشن مستقل اندروید (**اپلیکیشن کارکنان** و **اپلیکیشن مدیران**) طراحی شده است.

---

## اطلاعیه شفاف درباره وضعیت Build و اجرای تست در محیط تولید کد

> **نکته مهم و شفاف:** این سورس کد در محیطی تولید شده است که فاقد `.NET 10 SDK`، `Docker` و `PostgreSQL` بوده است. بنابراین دستورهای `dotnet build`، `dotnet ef` و `dotnet test` در این محیط اجرا **نشده‌اند** و هیچ ادعایی درباره تأیید کامپایل یا اجرای عملیاتی تست‌ها در این محیط وجود ندارد. پس از انتقال پوشه `ABRESAN.Backend` به سیستم توسعه یا سرور دارای `.NET 10 SDK` و `Docker`، لطفاً مطابق راهنمای `DEVELOPMENT_SETUP.md` دستورهای `dotnet restore`، `dotnet build` و `dotnet test` را اجرا و نتیجه را بررسی کنید.

---

## فناوری‌های کلیدی

- **پلتفرم و زبان:** ASP.NET Core Web API روی `.NET 10 LTS` (C#)
- **معماری:** Modular Monolith در ۴ لایه مجزا + پروژه تست مستقل (`Domain`، `Application`، `Infrastructure`، `Api`، `Tests`)
- **دیتابیس و ORM:** PostgreSQL 17+ با `Entity Framework Core 10` و `Npgsql` (تراکنش‌های ایمن با `ExecutionStrategy`، توالی اتمیک `personnel_code_seq`، Snapshot منطبق با Migration اولیه و اجرای Seeder صرفاً پس از اعمال کامل تمام Migrationها)
- **امنیت و احراز هویت:** PBKDF2-HMAC-SHA512 (۲۱۰ هزار دور)، JWT Access Token با اعتبارسنجی لحظه‌ای `SecurityStamp`، Refresh Token هش‌شده با چرخش خودکار و تشخیص استفاده مجدد (Reuse Detection)، قفل حساب پس از تلاش ناموفق، Rate Limiting سازگار با Reverse Proxy، و کنترل دسترسی Role-Based و Permission-Based
- **ممیزی (Audit Log):** جدول تغییرناپذیر (`Append-Only`) محافظت‌شده در سه لایه: API (صرفاً خواندنی)، `DbContext` و Trigger سطح دیتابیس PostgreSQL
- **مستندسازی و استاندارد API:** نسخه‌بندی `/api/v1/`، Swagger/OpenAPI (همراه با XML Comments)، RFC 9457 `ProblemDetails` و پشتیبانی از هدر `Idempotency-Key` (با مستثنی‌سازی امن مسیرهای `/api/v1/auth/`)
- **استقرار و کانتینرسازی:** فایل ساخت چندمرحله‌ای استاندارد `.NET 10` در مسیر `ABRESAN.Backend/docker/abresan-api.containerfile` (مرجع اصلی `docker-compose.yml`، به‌همراه نسخه همسان `ABRESAN.Backend/Dockerfile`، مستقل از `tests/` و `.sln`، اجرای غیرریشه با `USER $APP_UID`، پورت داخلی `8080` و فایل `.dockerignore`)، `docker-compose.yml` هم‌تراز با `.env.example` با `no-new-privileges:true` و بدون هیچ رمز پیش‌فرض، به همراه پشتیبانی بومی از `Windows Service`
- **تست‌های خودکار (`ABRESAN.Tests`):** مجموعه تست یکپارچه و امنیتی `xUnit` + `Testcontainers.PostgreSql` شامل تست‌های Migration و عدم وجود داده ساختگی، احراز هویت و نشست‌ها، محدودیت ۳ مدیر کل و محافظت از آخرین مدیر کل، تفکیک دسترسی و جداسازی واحدها، قطع همکاری با حفظ سوابق، `Idempotency-Key`، تغییرناپذیری Audit Log و تست‌های کامل ماژول عملیاتی حضور و غیاب (`AttendanceTests`)

---

## گزارش صادقانه وضعیت ماژول‌ها، محدودیت‌ها و قابلیت‌های تکمیل‌نشده

در نسخه فعلی، زیرساخت مرکزی به همراه **ماژول عملیاتی حضور و غیاب (Attendance)** پیاده‌سازی شده است. وضعیت شفاف تمام ۱۹ ماژول:

### ماژول‌های عملیاتی
1. **Identity & Access Management (IAM):** ورود امن، Bootstrap کنترل‌شده برای حداکثر ۳ مدیر کل مستقل، دعوت‌نامه ثبت‌نام، JWT + Refresh Token، لغو نشست‌ها، قفل حساب و تغییر رمز عبور.
2. **Employee Management (EMP):** پرونده پرسنلی، شماره پرسنلی یکتا (دستی یا خودکار)، تفکیک دسترسی بر اساس نقش/واحد، قطع همکاری با حفظ کامل سوابق و تاریخچه وضعیت.
3. **Organizational Structure (ORG):** واحدها (`Departments`)، گروه‌های کاری (`WorkGroups`) و سمت‌ها (`Positions`).
4. **Attendance (ATT — جدید و عملیاتی):** ثبت ورود و خروج با زمان رسمی سرور (UTC + نمایش `Asia/Tehran`)، جلوگیری از تردد تکراری و Idempotency یکتا، محدودسازی شبکه داخلی کارخانه (`INetworkAccessPolicy`) و دسترسی مدیریتی از طریق VPN مجاز، همگام‌سازی رویدادهای آفلاین با تفکیک زمان ادعایی دستگاه از زمان دریافت سرور و حذف تکرار (`ClientEventId`)، شناسایی خودکار تردد ناقص بدون تکمیل خودکار یا حذف، گردش کار درخواست اصلاح تردد توسط کارمند و تأیید توسط هر یک از ۳ مدیر کل، ثبت موقت اضطراری توسط سرپرست صرفاً در واحد مجاز تا زمان تأیید مدیر کل، مدیریت فراداده دستگاه‌های تردد و ثبت کامل رویدادها در `AuditLog`.
   - **مرز شفاف و صادقانه:** ماژول شیفت هنوز پیاده‌سازی نشده است؛ بنابراین `ShiftLinkStatus = Unassigned` باقی می‌ماند و **هیچ محاسبه ساختگی برای ساعت کاری، تأخیر، غیبت، اضافه‌کاری، کسری کار یا حقوق و دستمزد** انجام نمی‌شود. همچنین **هیچ سرویس جعلی تشخیص چهره، Liveness یا اثر انگشت** ساخته نشده است و درخواست احراز بیومتریک تا پیش از اتصال موتور واقعی صریحاً `503 Service Unavailable` برمی‌گرداند.
5. **Audit Logs (AUD):** ثبت خودکار رویدادهای امنیتی و عملیاتی با حذف مقادیر محرمانه و محافظت در برابر ویرایش/حذف.
6. **System Settings (SET):** مدیریت تنظیمات فنی سامانه (انحصاراً در اختیار مدیر کل) با مخفی‌سازی کلیدهای محرمانه.

### ماژول‌های دارای قرارداد پایه (نیازمند اتصال سرویس بیرونی)
- **Notifications / OTP (`IOtpProvider`):** قرارداد اتصال و سرویس `NullOtpProvider` پیاده‌سازی شده است. **هیچ سرویس پیامکی واقعی متصل نیست** و وضعیت آن صریحاً به صورت `NotConfigured` گزارش می‌شود.
- **Biometric Attendance Readiness:** ساختار ذخیره روش/نتیجه احراز و فراداده دستگاه‌ها آماده است (بدون ذخیره داده خام بیومتریک)، اما **اتصال به موتور واقعی تشخیص چهره / Liveness / سخت‌افزار اثر انگشت** هنوز انجام نشده است.

### ماژول‌های برنامه‌ریزی‌شده (فقط مرز معماری — فاقد Endpoint نمایشی)
- Shift Management، Leave & Mission، Overtime & Shortage، Discipline & Penalties، Rewards، Penalty Appeals، Factory & Workshops، Machinery & Equipment، Operator Assignment، Work Sessions، Reports (تجمیعی) و Backup & Recovery درون‌برنامه‌ای.

---

## فهرست مستندات پروژه

- `ARCHITECTURE.md` — معماری Modular Monolith، لایه‌ها و مرز توسعه ۱۹ ماژول
- `DATABASE.md` — طراحی جداول PostgreSQL، قیدها، Migration و قوانین نگهداری داده
- `API_DOCUMENTATION.md` — فهرست کامل Endpointهای `/api/v1/`، صفحه‌بندی، Idempotency و فرمت خطاها
- `SECURITY.md` — مدل امنیتی، نقش‌ها، Bootstrap اولیه، محافظت در برابر حملات و سیاست شبکه کارخانه
- `DEVELOPMENT_SETUP.md` — راه‌اندازی محیط توسعه با Docker Compose، اجرای Migration و تست‌های xUnit
- `DEPLOYMENT_WINDOWS.md` — راهنمای استقرار روی Windows Server داخلی کارخانه به صورت Windows Service
- `ENVIRONMENT_CONFIGURATION.md` — راهنمای کامل متغیرهای محیطی، Secret Store و تفکیک Development / Production
