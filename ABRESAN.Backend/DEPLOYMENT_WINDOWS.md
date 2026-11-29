# راهنمای استقرار در سرور ویندوز کارخانه (Windows Service)

این پروژه به گونه‌ای پیاده‌سازی شده است که بدون وابستگی سخت‌افزاری خاص یا IP قفل‌شده در کد، به عنوان **Windows Service** بومی روی سرور داخلی کارخانه اجرا شود.

---

## ۱. پیش‌نیازهای سرور داخلی کارخانه

1. نصب **ASP.NET Core 10 Runtime Hosting Bundle** روی Windows Server (یا انتشار به صورت Self-Contained).
2. نصب **PostgreSQL 17+** روی سرور داخلی و تنظیم `listen_addresses = 'localhost'` در `postgresql.conf` تا دیتابیس به هیچ عنوان از بیرون قابل دسترسی نباشد.
3. استفاده از یک **Reverse Proxy** داخلی (IIS با ARR یا Nginx / Caddy) با گواهی TLS برای مدیریت HTTPS و قرار دادن آدرس آن در `NetworkPolicy:TrustedProxies`.

---

## ۲. انتشار (Publish) سورس کد برای ویندوز

```powershell
dotnet publish src\ABRESAN.Api\ABRESAN.Api.csproj `
  -c Release `
  -r win-x64 `
  --self-contained false `
  -o C:\Services\ABRESAN.Backend
```

---

## ۳. تنظیم متغیرهای محیطی Production (خارج از فایل‌های کد)

در محیط Production هرگز رمز دیتابیس یا `Jwt__SigningKey` را در `appsettings.Production.json` ننویسید. از متغیرهای محیطی سطح سیستم (Machine Environment Variables) یا Windows Credential / Secret Store استفاده کنید:

```powershell
[Environment]::SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Production", "Machine")
[Environment]::SetEnvironmentVariable("ASPNETCORE_URLS", "http://127.0.0.1:5080", "Machine")
[Environment]::SetEnvironmentVariable("ConnectionStrings__DefaultConnection", "Host=127.0.0.1;Port=5432;Database=abresan_factory_prod;Username=abresan_prod;Password=<STRONG_PASSWORD>;Include Error Detail=false", "Machine")
[Environment]::SetEnvironmentVariable("Jwt__SigningKey", "<MIN_32_BYTE_RANDOM_SECRET>", "Machine")
[Environment]::SetEnvironmentVariable("AuthSecurity__AuthRateLimitPerMinute", "20", "Machine")
[Environment]::SetEnvironmentVariable("NetworkPolicy__TrustedProxies__0", "127.0.0.1/32", "Machine")
[Environment]::SetEnvironmentVariable("NetworkPolicy__FactoryLanCidrs__0", "<FACTORY_LAN_SUBNET_CIDR>", "Machine")
[Environment]::SetEnvironmentVariable("NetworkPolicy__ManagerVpnCidrs__0", "<MANAGER_VPN_SUBNET_CIDR>", "Machine")
[Environment]::SetEnvironmentVariable("Cors__AllowedOrigins__0", "https://factory-admin.abresan.internal", "Machine")
```

> برای کاهش ریسک، یک حساب سرویس محدود ویندوز (Service Account) با دسترسی صرفاً به پوشه `C:\Services\ABRESAN.Backend` و پوشه لاگ ایجاد کنید.

---

## ۴. اعمال Migration کنترل‌شده در Production

در `appsettings.Production.json` گزینه `Database:AutoMigrateOnStartup` به صورت پیش‌فرض `false` است (در صورت اجرا پیش از اعمال Migration، سرویس خطای نامشخص ایجاد نمی‌کند و صرفاً هشدار عدم اعمال Migration ثبت می‌نماید). ابتدا با تنظیم متغیر `ABRESAN_DESIGNTIME_CONNECTION` اسکریپت SQL تولید و بررسی شده، سپس روی دیتابیس Production اجرا می‌شود:

```powershell
$env:ABRESAN_DESIGNTIME_CONNECTION = "Host=127.0.0.1;Port=5432;Database=abresan_factory_prod;Username=abresan_prod;Password=<STRONG_PASSWORD>"

dotnet ef migrations script --idempotent `
  --project src\ABRESAN.Infrastructure\ABRESAN.Infrastructure.csproj `
  --startup-project src\ABRESAN.Api\ABRESAN.Api.csproj `
  --output migration_prod.sql

Remove-Item Env:\ABRESAN_DESIGNTIME_CONNECTION
psql -h 127.0.0.1 -U abresan_prod -d abresan_factory_prod -f migration_prod.sql
```

---

## ۵. نصب و اجرای Windows Service

در PowerShell با دسترسی Administrator:

```powershell
sc.exe create "ABRESAN.FactoryBackend" `
  binPath= "C:\Services\ABRESAN.Backend\ABRESAN.Api.exe" `
  start= auto `
  DisplayName= "ABRESAN Factory Management Backend"

sc.exe description "ABRESAN.FactoryBackend" "Core REST API backend for ABRESAN Factory Management System"
sc.exe failure "ABRESAN.FactoryBackend" reset= 86400 actions= restart/5000/restart/15000/restart/30000
sc.exe start "ABRESAN.FactoryBackend"
```

---

## ۶. راه‌اندازی یک‌باره سه مدیر کل اولیه

1. موقتاً متغیرهای `Bootstrap__Enabled=true` و `Bootstrap__SetupSecret=<ONE_TIME_SECRET>` را تنظیم و سرویس را Restart کنید.
2. درخواست `POST /api/v1/auth/bootstrap/general-managers` را از شبکه داخلی کارخانه با مشخصات ۱ تا ۳ مدیر کل مستقل ارسال کنید.
3. بلافاصله `Bootstrap__Enabled=false` را تنظیم، `Bootstrap__SetupSecret` را حذف و سرویس را Restart کنید.

---

## ۷. پشتیبان‌گیری منظم PostgreSQL

پیشنهاد می‌شود یک Windows Scheduled Task روزانه برای `pg_dump` فشرده و رمزنگاری‌شده روی هارد دوم یا NAS داخلی کارخانه تنظیم شود:

```powershell
pg_dump -h 127.0.0.1 -U abresan_prod -Fc -f "D:\Backups\abresan_$(Get-Date -Format yyyyMMdd_HHmm).dump" abresan_factory_prod
```
