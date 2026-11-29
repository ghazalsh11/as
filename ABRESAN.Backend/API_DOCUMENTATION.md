# مستندات API — نسخه `/api/v1/`

تمام Endpointهای عملیاتی تحت پیشوند `/api/v1/` قرار دارند، منحصراً DTOهای مستقل برمی‌گردانند و خطاها را مطابق استاندارد **RFC 9457 (`ProblemDetails`)** به همراه `requestId` ارسال می‌کنند.

## هدرهای استاندارد

- `Authorization: Bearer <access_token>` برای تمام مسیرهای نیازمند احراز هویت.
- `X-Correlation-Id` (اختیاری): برای ردیابی زنجیره درخواست از اپلیکیشن اندروید تا لاگ سرور.
- `Idempotency-Key` (اختیاری، حداکثر ۱۲۸ کاراکتر): قابل ارسال در درخواست‌های `POST` و `PUT` حساس برای جلوگیری از تکرار عملیات در صورت قطع و وصل شبکه.
- `X-Bootstrap-Secret`: فقط برای راه‌اندازی یک‌باره مدیران کل اولیه.

---

## ۱. احراز هویت و نشست‌ها (`/api/v1/auth`)

| متد | مسیر | دسترسی | توضیح |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/v1/auth/bootstrap/status` | عمومی | بررسی وضعیت انجام‌شدن یا نشدن راه‌اندازی اولیه مدیران کل. |
| `POST` | `/api/v1/auth/bootstrap/general-managers` | هدر `X-Bootstrap-Secret` | ایجاد یک‌باره ۱ تا ۳ حساب مستقل مدیر کل. پس از اولین اجرا برای همیشه `409 Conflict` می‌دهد. |
| `POST` | `/api/v1/auth/login` | عمومی (Rate-Limited) | ورود با نام کاربری، رمز عبور و شناسه مستقل دستگاه؛ صدور Access Token و Refresh Token. |
| `POST` | `/api/v1/auth/refresh` | عمومی (Rate-Limited) | چرخش Refresh Token؛ در صورت استفاده مجدد از توکن قبلی، کل خانواده توکن باطل می‌شود. |
| `POST` | `/api/v1/auth/register` | عمومی (Rate-Limited) | ثبت‌نام کنترل‌شده کارمند جدید صرفاً با کد دعوت‌نامه معتبر و تطابق شماره موبایل. |
| `POST` | `/api/v1/auth/logout` | احراز هویت شده | خروج و ابطال Refresh Token فعلی + ثبت Audit Log. |
| `GET` | `/api/v1/auth/sessions` | احراز هویت شده | مشاهده فهرست نشست‌های فعال کاربر جاری. |
| `POST` | `/api/v1/auth/sessions/{sessionId}/revoke` | احراز هویت شده | لغو یک نشست مشخص (مالک نشست یا مدیر کل). |
| `POST` | `/api/v1/auth/sessions/revoke-all` | احراز هویت شده | لغو تمام نشست‌های کاربر و چرخش فوری `SecurityStamp`. |
| `POST` | `/api/v1/auth/change-password` | احراز هویت شده | تغییر رمز عبور و ابطال نشست‌های قبلی. |
| `GET` | `/api/v1/auth/otp/status` | احراز هویت شده | گزارش شفاف وضعیت اتصال سرویس پیامک/OTP (`NotConfigured` تا زمان اتصال واقعی). |

---

## ۲. مدیریت کاربران و نقش‌ها (`/api/v1/users`)

| متد | مسیر | مجوز لازم | توضیح |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/v1/users` | `users.read` | فهرست صفحه‌بندی‌شده کاربران (`page`, `pageSize`, `search`, `sortBy`, `sortDescending`). |
| `GET` | `/api/v1/users/{userId}` | `users.read` | جزئیات کاربر شامل نقش‌ها، مجوزها و وضعیت قفل حساب. |
| `PUT` | `/api/v1/users/{userId}/roles` | `users.assign_roles` | تغییر نقش کاربر با الزام ثبت `Reason`، کنترل سقف ۳ مدیر کل و محافظت از آخرین مدیر کل. |
| `PUT` | `/api/v1/users/{userId}/status` | `users.manage` | فعال یا غیرفعال کردن کاربر با ابطال فوری نشست‌ها و ثبت `Reason`. |
| `POST` | `/api/v1/users/{userId}/unlock` | `users.manage` | بازگشایی قفل حساب کاربر پس از تلاش‌های ناموفق ورود. |
| `POST` | `/api/v1/users/{userId}/revoke-sessions` | `sessions.manage_any` | لغو فوری تمام نشست‌های کاربر مشخص توسط مدیر کل. |

---

## ۳. مدیریت کارکنان (`/api/v1/employees`)

| متد | مسیر | سیاست دسترسی | توضیح |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/v1/employees/me` | `employees.read_self` | دریافت پرونده پرسنلی شخص کاربر جاری. |
| `GET` | `/api/v1/employees` | نقش‌محور (Scoped) | مدیر کل/منابع انسانی/حسابداری: کل کارکنان؛ سرپرست: فقط واحد/گروه کاری خود؛ کارمند: فقط خودش. |
| `GET` | `/api/v1/employees/{employeeId}` | مالکیت / واحد | دسترسی کارمند به کارمند دیگر و سرپرست به واحد دیگر با `403 Forbidden` مسدود می‌شود. |
| `POST` | `/api/v1/employees` | `employees.create` | ایجاد پرونده پرسنلی با شماره پرسنلی دستی یا خودکار (`ABR-01001`). |
| `PUT` | `/api/v1/employees/{employeeId}` | `employees.update` | ویرایش اطلاعات پرونده پرسنلی با الزام ثبت `Reason`. |
| `POST` | `/api/v1/employees/{employeeId}/terminate` | `employees.terminate` | ثبت قطع همکاری، غیرفعالسازی حساب کاربری، ابطال نشست‌ها و حفظ کامل سوابق (بدون `DELETE`). |
| `GET` | `/api/v1/employees/{employeeId}/status-history` | مالکیت / واحد | مشاهده تاریخچه تغییر وضعیت اشتغال کارمند. |

---

## ۴. ساختار سازمانی و دعوت‌نامه‌ها (`/api/v1/organization`)

- `GET/POST /api/v1/organization/departments`
- `GET/POST /api/v1/organization/work-groups`
- `GET/POST /api/v1/organization/positions`
- `GET/POST /api/v1/organization/invitations` و `POST /api/v1/organization/invitations/{id}/revoke`

---

## ۵. گزارش ممیزی (`/api/v1/audit-logs`) — صرفاً خواندنی

- `GET /api/v1/audit-logs`: فیلتر بر اساس `actorUserId`، `actionType`، `entityName`، `isSecurityEvent`، بازه زمانی UTC (`fromUtc`, `toUtc`) و صفحه‌بندی.
- مدیر کل تمام رویدادها را می‌بیند؛ سرپرست تنها رویدادهای کاربران واحد خود را مشاهده می‌کند.
- هیچ متد `POST`، `PUT`، `PATCH` یا `DELETE` وجود ندارد.

---

## ۶. سیستم و سلامت (`/api/v1/system` و `/health/*`)

- `GET /api/v1/system/overview`: اطلاعات محیط، زمان UTC سرور، منطقه زمانی نمایش (`Asia/Tehran`)، وضعیت OTP و فهرست شفاف وضعیت ۱۹ ماژول.
- `GET /api/v1/system/network-policy/evaluate` (`system_settings.read`): بررسی سیاست شبکه و Reverse Proxy برای درخواست جاری.
- `GET/PUT /api/v1/system/settings` (`system_settings.read` / `system_settings.manage`): انحصاراً برای مدیر کل (منابع انسانی و حسابداری دسترسی ندارند).
- `GET /health/live` و `GET /health/ready`: بررسی زنده بودن سرویس و اتصال واقعی به PostgreSQL.

---

## ۷. حضور و غیاب عملیاتی (`/api/v1/attendance`)

> **قوانین کلیدی:** هیچ متد `PUT`، `PATCH` یا `DELETE` مستقیم روی رکوردهای تردد وجود ندارد. زمان اصلی ثبت توسط سرور (UTC + نمایش `Asia/Tehran`) تعیین می‌شود، هویت کارمند صرفاً از توکن احراز هویت‌شده استخراج می‌شود و هیچ محاسبه ساختگی شیفت/حقوق انجام نمی‌شود.

| متد | مسیر | مجوز / سیاست دسترسی | توضیح |
| :--- | :--- | :--- | :--- |
| `POST` | `/api/v1/attendance/check-in` | `attendance.check_in_out` + شبکه داخلی کارخانه | ثبت ورود کارمند احراز هویت‌شده با `IdempotencyKey` یکتا، جلوگیری از ورود تکراری و ثبت `AuditLog`. |
| `POST` | `/api/v1/attendance/check-out` | `attendance.check_in_out` + شبکه داخلی کارخانه | ثبت خروج برای ورود باز کارمند احراز هویت‌شده با جلوگیری از خروج تکراری. |
| `POST` | `/api/v1/attendance/offline-sync` | `attendance.check_in_out` + شبکه داخلی کارخانه | همگام‌سازی دسته‌ای رویدادهای آفلاین با تفکیک `DeviceClaimedAtUtc` از `ServerReceivedAtUtc` و حذف تکرار بر اساس `ClientEventId`. |
| `GET` | `/api/v1/attendance/me` | `attendance.read_self` | مشاهده ترددهای شخصی کارمند احراز هویت‌شده با فیلتر تاریخ و وضعیت. |
| `GET` | `/api/v1/attendance` | نقش‌محور (Scoped) | مدیر کل/HR/حسابداری: کل سازمان؛ سرپرست: فقط واحد/گروه کاری خود؛ کارمند: فقط خودش. |
| `GET` | `/api/v1/attendance/{recordId}` | مالکیت / واحد / مدیر | جزئیات کامل رکورد تردد شامل رویدادها (`Events`)، درخواست‌های اصلاح (`CorrectionRequests`) و بررسی‌های مدیر (`Reviews`). |
| `GET` | `/api/v1/attendance/incomplete` | `attendance.read_unit` یا `attendance.read_reports` | شناسایی خودکار ترددهای بازِ منقضی به عنوان `Incomplete` (بدون تکمیل خودکار یا حذف) و نمایش فهرست ترددهای ناقص. |
| `POST` | `/api/v1/attendance/{recordId}/resolve-incomplete` | مدیر کل (`attendance.approve`) + LAN/VPN مدیران | تعیین تکلیف تردد ناقص توسط مدیر کل با ثبت نظر الزامی، `AttendanceReview` و `AuditLog`. |
| `POST` | `/api/v1/attendance/corrections` | `attendance.request_correction` (فقط رکورد خود کارمند) | ثبت درخواست اصلاح تردد توسط کارمند برای رکورد خودش (تلاش روی رکورد همکار با `403` مسدود می‌شود). |
| `GET` | `/api/v1/attendance/corrections` | نقش‌محور (Scoped) | پیگیری وضعیت درخواست‌های اصلاح تردد. |
| `POST` | `/api/v1/attendance/corrections/{correctionRequestId}/review` | مدیر کل (`attendance.approve`) + LAN/VPN مدیران | تأیید یا رد درخواست اصلاح؛ تأیید هر یک از حداکثر ۳ مدیر کل کفایت می‌کند و مقادیر قبل/بعد در `AuditLog` ثبت می‌شود. |
| `POST` | `/api/v1/attendance/temporary` | `attendance.register_temporary` (سرپرست فقط در واحد خود) | ثبت موقت تردد اضطراری با دلیل الزامی و وضعیت `PendingManagerApproval`. |
| `POST` | `/api/v1/attendance/temporary/{recordId}/review` | مدیر کل (`attendance.approve`) + LAN/VPN مدیران | تأیید نهایی یا رد تردد موقت سرپرست (رکورد ردشده حذف نمی‌شود و با وضعیت `Rejected` نگهداری می‌گردد). |
| `GET/POST` | `/api/v1/attendance/devices` | `attendance.devices.manage` (مدیر کل) | مشاهده و ثبت فراداده دستگاه‌های مجاز حضور و غیاب (بدون ذخیره داده خام بیومتریک). |
| `POST` | `/api/v1/attendance/devices/{deviceId}/revoke` | `attendance.devices.manage` (مدیر کل) | ابطال دستگاه حضور و غیاب با دلیل الزامی. |
