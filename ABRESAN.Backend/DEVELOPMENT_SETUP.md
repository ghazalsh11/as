# راهنمای راه‌اندازی محیط توسعه (Development Setup)

## پیش‌نیازها

- [.NET 10 SDK (LTS)](https://dotnet.microsoft.com/download/dotnet/10.0)
- Docker Desktop یا Docker Engine + Docker Compose (برای ساخت تصویر چندمرحله‌ای، PostgreSQL 17 و اجرای Testcontainers)
- ابزار خط فرمان EF Core (اختیاری برای تولید Migrationهای جدید):

```bash
dotnet tool install --global dotnet-ef
```

---

## گام ۱: تنظیم فایل محیطی `.env` (بدون هیچ رمز پیش‌فرض در سورس کد)

در پوشه `ABRESAN.Backend/` یک کپی از `.env.example` بسازید و مقادیر نمونه را با کلیدهای تصادفی قوی جایگزین کنید:

```bash
cd ABRESAN.Backend
cp .env.example .env
```

برای تولید کلیدهای امن تصادفی (۳۲+ بایت) می‌توانید از دستور زیر استفاده کنید:

```bash
openssl rand -base64 48
```

متغیرهای اجباری در فایل `.env`:
- `POSTGRES_DB`، `POSTGRES_USER` و `POSTGRES_PASSWORD` (رشته اتصال سرویس `abresan-api` در `docker-compose.yml` به‌صورت خودکار از همین سه متغیر ساخته می‌شود تا هیچ ناهماهنگی رمزی رخ ندهد).
- `Jwt__SigningKey` (حداقل ۳۲ کاراکتر تصادفی).
- `Bootstrap__Enabled` و `Bootstrap__SetupSecret` (حداقل ۳۲ کاراکتر تصادفی — صرفاً برای راه‌اندازی یک‌باره ۱ تا ۳ مدیر کل اولیه).
- `AuthSecurity__AuthRateLimitPerMinute` (پیش‌فرض: `20` درخواست در دقیقه به ازای هر IP کلاینت).

> فایل `.env` در `.gitignore` و `.dockerignore` قرار دارد و هرگز وارد Git یا تصویر Docker نمی‌شود.

---

## گام ۲: اجرا با Docker Compose (PostgreSQL 17 + Backend .NET 10)

ساخت تصویر چندمرحله‌ای از `ABRESAN.Backend/docker/abresan-api.containerfile` (همسان با `ABRESAN.Backend/Dockerfile` و با `.dockerignore` که `tests/`، `.sln`، فایل‌های `.env*` و مستندات را خارج نگه می‌دارد؛ Restore و Publish صرفاً روی `src/ABRESAN.Api/ABRESAN.Api.csproj` و ۳ لایه وابسته آن انجام می‌شود) و بالا آوردن سرویس‌های `postgres` و `abresan-api`:

```bash
docker compose up --build -d
```

رفتار کانتینرها پس از اجرا:
- سرویس `abresan-api` با کاربر غیرریشه (`USER $APP_UID`) و `no-new-privileges:true` روی پورت داخلی `8080` اجرا شده و صرفاً روی `127.0.0.1:5080` (قابل تنظیم با `ABRESAN_API_HTTP_PORT`) منتشر می‌شود.
- سرویس `postgres` صرفاً روی `127.0.0.1:5432` در دسترس است و `abresan-api` منتظر وضعیت `service_healthy` آن می‌ماند.
- در حالت `ASPNETCORE_ENVIRONMENT=Development` گزینه `Database:AutoMigrateOnStartup=true` فعال است؛ ابتدا Migrationها اعمال می‌شوند و `SystemReferenceDataSeeder` فقط زمانی اجرا می‌شود که تمام Migrationها اعمال شده و هیچ Migration معوقی باقی نمانده باشد (`Applied > 0 && Pending == 0`). در `Production` اجرای خودکار Migration غیرفعال است و Seeder پیش از اعمال دستی Migrationها اجرا نخواهد شد.
- بررسی زنده‌بودن سرویس: `http://127.0.0.1:5080/health/live`
- بررسی اتصال دیتابیس: `http://127.0.0.1:5080/health/ready`
- مستندات Swagger (فقط زمانی که `Swagger__Enabled=true` یا `Development` باشد): `http://127.0.0.1:5080/swagger`

---

## گام ۳: اجرای مستقیم با `dotnet` (در کنار PostgreSQL کانتینر)

اگر مایل هستید فقط PostgreSQL در Docker اجرا شود و API را مستقیم با CLI یا IDE دیباگ کنید:

```bash
docker compose up -d postgres
```

سپس مقادیر محرمانه توسعه را در `dotnet user-secrets` تنظیم کنید (بدون نوشتن رمز در `appsettings*.json`):

```bash
dotnet user-secrets init --project src/ABRESAN.Api/ABRESAN.Api.csproj
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=127.0.0.1;Port=5432;Database=abresan_factory_dev;Username=abresan_app;Password=YOUR_DEV_PASSWORD" --project src/ABRESAN.Api/ABRESAN.Api.csproj
dotnet user-secrets set "Jwt:SigningKey" "YOUR_RANDOM_BASE64_KEY_MIN_32_CHARS" --project src/ABRESAN.Api/ABRESAN.Api.csproj
dotnet user-secrets set "Bootstrap:Enabled" "true" --project src/ABRESAN.Api/ABRESAN.Api.csproj
dotnet user-secrets set "Bootstrap:SetupSecret" "YOUR_ONE_TIME_BOOTSTRAP_SECRET_MIN_32_CHARS" --project src/ABRESAN.Api/ABRESAN.Api.csproj
```

ساخت و اجرای API:

```bash
dotnet restore ABRESAN.Backend.sln
dotnet build ABRESAN.Backend.sln
dotnet run --project src/ABRESAN.Api/ABRESAN.Api.csproj
```

---

## گام ۴: کار با EF Core Migrations

به دلیل حذف کامل هرگونه رمز پیش‌فرض از `DesignTimeDbContextFactory.cs`، پیش از اجرای دستورهای `dotnet ef` باید یکی از متغیرهای `ABRESAN_DESIGNTIME_CONNECTION` یا `ConnectionStrings__DefaultConnection` در محیط پوسته (Shell) تنظیم شده باشد:

```bash
export ABRESAN_DESIGNTIME_CONNECTION="Host=127.0.0.1;Port=5432;Database=abresan_factory_dev;Username=abresan_app;Password=YOUR_DEV_PASSWORD"

dotnet ef database update \
  --project src/ABRESAN.Infrastructure/ABRESAN.Infrastructure.csproj \
  --startup-project src/ABRESAN.Api/ABRESAN.Api.csproj
```

---

## گام ۵: اجرای تست‌های خودکار (`ABRESAN.Tests` با xUnit + PostgreSQL مستقل)

پروژه `tests/ABRESAN.Tests/ABRESAN.Tests.csproj` با استفاده از `Testcontainers.PostgreSql` برای هر کلاس تست یک کانتینر PostgreSQL 17 ایزوله بالا می‌آورد، Migrationهای واقعی (`20261129000000_InitialCoreSchema` و `20261130000000_AddAttendanceModule`) را اعمال می‌کند، عدم وجود هرگونه داده ساختگی را بررسی می‌کند و پس از پایان، کانتینر را پاک می‌کند:

```bash
dotnet test ABRESAN.Backend.sln --verbosity normal
```

تست‌های پوشش‌داده‌شده در نسخه فعلی:
1. `DatabaseAndMigrationTests`: اتصال PostgreSQL، اعمال هر دو Migration، عدم وجود داده عملیاتی ساختگی (شامل جداول حضور و غیاب)، تغییرناپذیری Audit Log در لایه `DbContext` و Trigger SQL (`UPDATE` و `DELETE`)، جلوگیری از حذف فیزیکی `Employee`، و تولید شماره‌های پرسنلی متوالی در تراکنش.
2. `AuthenticationTests`: Bootstrap کنترل‌شده حداکثر ۳ مدیر کل (یک‌بارمصرف)، ورود و قفل حساب، چرخش Refresh Token و تشخیص استفاده مجدد (Reuse Detection)، انقضای Access/Refresh Token، مشاهده و لغو نشست تکی و کلی، خروج با بدنه خالی، تغییر رمز عبور و ابطال فوری توکن‌ها، ثبت‌نام کنترل‌شده با دعوت‌نامه، و گزارش شفاف وضعیت `NotConfigured` برای OTP.
3. `AuthorizationAndIsolationTests`: جداسازی داده‌های کارکنان و سرپرستان در سطح واحد/گروه کاری، محدودیت دسترسی HR و حسابداری، محدودیت ۳ مدیر کل از مسیر ارتقای نقش و دعوت‌نامه، محافظت از آخرین مدیر کل، به‌روزرسانی تفاضلی نقش‌ها، قطع همکاری با حفظ سوابق و مسدودسازی فوری دسترسی، و محدودسازی Audit Log بر اساس نقش و واحد.
4. `AuditLogAndValidationTests`: ثبت خودکار رویدادها و حذف مقادیر محرمانه، رد شدن متدهای `POST`/`PUT`/`DELETE` روی Audit Log با کد `405`، رفتار `Idempotency-Key` (بازپخش `201`، تعارض `409` و عدم کش شدن `/api/v1/auth/` در دیتابیس)، خطاهای `ProblemDetails` و سیاست دسترسی شبکه کارخانه.
5. `AttendanceTests`: ثبت ورود و خروج با زمان سرور، جلوگیری از تردد تکراری و Idempotency، مسدودسازی شبکه غیرمجاز و هدر جعلی `X-Forwarded-For` در برابر LAN کارخانه و VPN مدیران، جداسازی داده‌های کارکنان و سرپرستان، همگام‌سازی آفلاین با تفکیک زمان دستگاه از سرور و حذف تکرار بازپخش، درخواست اصلاح کارمند و تأیید توسط یکی از ۳ مدیر کل با Audit Log کامل، ثبت موقت سرپرست در محدوده واحد مجاز و تأیید مدیر کل، مسدودسازی تغییر مستقیم و حذف سخت در API و DbContext و PostgreSQL Trigger، شناسایی و تعیین تکلیف تردد ناقص، و گزارش صادقانه `503` برای احراز بیومتریک پیش از اتصال سرویس واقعی.
