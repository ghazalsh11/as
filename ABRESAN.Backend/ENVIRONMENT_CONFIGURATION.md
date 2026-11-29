# پیکربندی محیط‌ها (Environment Configuration)

سامانه حداقل دو محیط کاملاً مستقل **Development** و **Production** دارد. تمامی مقادیر محرمانه و آدرس‌های شبکه از طریق Environment Variables یا Secret Store تزریق می‌شوند تا تغییر آدرس سرور کارخانه هرگز نیازمند تغییر در کد Backend یا بازنویسی اپلیکیشن‌های اندروید نباشد.

---

## جدول کلیدهای پیکربندی

| کلید Environment Variable | الزامی | محیط توسعه (`Development`) | محیط عملیاتی (`Production`) | توضیح |
| :--- | :---: | :--- | :--- | :--- |
| `ASPNETCORE_ENVIRONMENT` | بله | `Development` | `Production` | تعیین رفتار محیط (Swagger، جزئیات خطا، AutoMigrate). |
| `ConnectionStrings__DefaultConnection` | بله | دیتابیس Docker محلی | PostgreSQL سرور داخلی کارخانه | رشته اتصال PostgreSQL؛ هرگز در کد ذخیره نمی‌شود. |
| `Jwt__SigningKey` | بله | کلید تصادفی توسعه (حداقل ۳۲ کاراکتر) | کلید تصادفی مستقل Production | کلید امضای توکن‌های JWT؛ در صورت نبودن، برنامه در Startup متوقف می‌شود. |
| `Jwt__Issuer` / `Jwt__Audience` | بله | `abresan-factory-backend` | `abresan-factory-backend` | اعتبارسنجی صادرکننده و مخاطب توکن. |
| `Jwt__AccessTokenMinutes` | خیر | `15` | `15` | مدت اعتبار Access Token (۵ تا ۱۲۰ دقیقه). |
| `Jwt__RefreshTokenDays` | خیر | `14` | `14` | مدت اعتبار Refresh Token (۱ تا ۹۰ روز). |
| `AuthSecurity__MaxFailedLoginAttempts` | خیر | `5` | `5` | حداکثر تلاش ناموفق پیش از قفل حساب. |
| `AuthSecurity__LockoutMinutes` | خیر | `15` | `15` | مدت قفل حساب بر حسب دقیقه. |
| `Bootstrap__Enabled` | خیر | `true` (فقط هنگام اولین اجرا) | `false` (پس از اولین اجرا) | فعال/غیرفعال‌سازی مسیر Bootstrap مدیران کل. |
| `Bootstrap__SetupSecret` | هنگام Bootstrap | کلید یک‌بارمصرف (۳۲+ کاراکتر) | پس از Bootstrap حذف شود | کلید هدر `X-Bootstrap-Secret`. |
| `Cors__AllowedOrigins__0` | در صورت وب‌کلاینت | آدرس کلاینت محلی | دامنه‌های مجاز داخلی | هرگز از `*` استفاده نمی‌شود. |
| `NetworkPolicy__TrustedProxies__0` | بله | `127.0.0.1/32` | IP/CIDR Reverse Proxy کارخانه | فقط هدرهای ارسالی از این پروکسی‌ها معتبرند. |
| `NetworkPolicy__FactoryLanCidrs__0` | بله | `192.168.0.0/16` | ساب‌نت دقیق LAN کارخانه | رنج شبکه داخلی کارخانه برای سیاست تردد. |
| `NetworkPolicy__ManagerVpnCidrs__0` | اختیاری | `172.16.0.0/12` | رنج VPN اختصاصی مدیران | دسترسی امن از راه دور برای مدیران. |
| `Swagger__Enabled` | خیر | `true` | `false` | جلوگیری از افشای مستندات API در Production. |
| `Database__AutoMigrateOnStartup` | خیر | `true` | `false` | در Production فقط Migration کنترل‌شده با اسکریپت SQL. |
| `Otp__Provider` | خیر | `None` | نام درگاه متصل‌شده | تا زمان اتصال واقعی سرویس پیامک، `None` باقی می‌ماند. |
| `Otp__RequirePhoneVerificationOnRegister` | خیر | `false` | `false` تا زمان اتصال SMS | در صورت `true` بودن بدون درگاه، ثبت‌نام با `503` متوقف می‌شود. |

---

## سیاست تغییر آدرس سرور در اپلیکیشن‌های اندروید

اپلیکیشن کارکنان و اپلیکیشن مدیران باید آدرس پایه سرور (`BaseUrl`) را از فایل تنظیمات/پروفایل محیطی (`BuildConfig` یا تنظیمات دامنه داخلی مانند `https://api.abresan.internal/api/v1/`) بخوانند. به دلیل استفاده از DNS داخلی یا Reverse Proxy در سرور کارخانه، تغییر IP داخلی سرور نیازمند بازنویسی کد اپلیکیشن‌ها نخواهد بود.
