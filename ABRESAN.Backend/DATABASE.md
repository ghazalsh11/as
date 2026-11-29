# طراحی دیتابیس PostgreSQL — ABRESAN Backend

## اصول پایه‌ای طراحی دیتابیس

- **موتور دیتابیس:** PostgreSQL 17+ از طریق درایور رسمی `Npgsql.EntityFrameworkCore.PostgreSQL`.
- **کلیدهای اصلی:** از نوع `uuid` با تولید ترتیبی `Guid.CreateVersion7()` برای کارایی بالای Indexها (B-Tree) بدون افشای شمارنده ترتیبی.
- **مدیریت همزمانی (Concurrency):** ستون سیستمی `xmin` در PostgreSQL به عنوان Optimistic Concurrency Token روی موجودیت‌های پایه نگاشت شده است.
- **جلوگیری از حذف آبشاری ناخواسته:** تمامی کلیدهای خارجی با `DeleteBehavior.Restrict` تعریف شده‌اند.
- **قانون عدم وجود داده ساختگی:** در فرایند Migration و Seed، **هیچ کارمند، مدیر، دستگاه، سالن، شیفت، تردد، جریمه یا پاداش ساختگی** درج نمی‌شود. تنها جدول‌های مرجع `roles`، `permissions` و `role_permissions` به صورت Idempotent مقداردهی می‌شوند.

---

## فهرست جداول نسخه اولیه (`20261129000000_InitialCoreSchema`)

| نام جدول | کاربرد و قیدهای کلیدی |
| :--- | :--- |
| `users` | حساب‌های کاربری، `NormalizedUsername` یکتا، `PasswordHash`، `SecurityStamp`، شمارنده خطای ورود و `LockoutEndUtc`. |
| `roles` | ۵ نقش رسمی سازمانی (`GeneralManager`، `Supervisor`، `HumanResources`، `Accounting`، `Employee`) با `Code` یکتا. |
| `permissions` | مجوزهای ریزدانه عملیاتی با `Code` یکتا و دسته‌بندی `Module`. |
| `user_roles` | نگاشت چندبه‌چند کاربر به نقش به همراه `AssignedAtUtc` و `AssignedByUserId`. |
| `role_permissions` | نگاشت چندبه‌چند نقش به مجوزها. |
| `refresh_tokens` | ذخیره هش SHA-256 توکن‌های Refresh (`TokenHash` یکتا)، `TokenFamilyId` برای تشخیص Reuse، زمان انقضا و ابطال. |
| `devices` | شناسه مستقل دستگاه کلاینت (`UserId + DeviceIdentifier` یکتا)، پلتفرم، وضعیت اعتماد و ابطال دستگاه. |
| `departments` | واحدهای سازمانی سلسله‌مراتبی با `Code` یکتا و ارجاع به سرپرست واحد. |
| `work_groups` | گروه‌های کاری زیرمجموعه واحد سازمانی با `Code` یکتا. |
| `positions` | سمت‌های سازمانی زیرمجموعه واحد با `Code` یکتا. |
| `employees` | پرونده پرسنلی با `PersonnelCode` یکتا (دستی یا خودکار از Sequence `personnel_code_seq`)، وضعیت اشتغال و `IsArchived`. |
| `employee_status_histories` | تاریخچه تغییر وضعیت پرسنلی (شامل قطع همکاری، دلیل و کاربر تغییر‌دهنده). |
| `invitations` | دعوت‌نامه‌های کنترل‌شده ثبت‌نام؛ کد دعوت‌نامه تنها به صورت هش SHA-256 (`CodeHash` یکتا) ذخیره می‌شود. |
| `audit_logs` | گزارش ممیزی تغییرناپذیر با ستون‌های `jsonb` برای `OldValuesJson` و `NewValuesJson` و Trigger سطح PostgreSQL برای جلوگیری از `UPDATE`/`DELETE`. |
| `system_settings` | تنظیمات فنی کلید-مقدار با `Key` یکتا و پرچم `IsSecret`. |
| `idempotency_records` | ذخیره کلیدهای `Idempotency-Key` برای جلوگیری از ثبت تکراری عملیات حساس در شبکه ناپایدار. |

---

## فهرست جداول ماژول حضور و غیاب (`20261130000000_AddAttendanceModule`)

| نام جدول | کاربرد و قیدهای کلیدی |
| :--- | :--- |
| `attendance_devices` | فراداده دستگاه‌ها و ترمینال‌های مجاز حضور و غیاب (`DeviceCode` یکتا)، پرچم‌های آمادگی بیومتریک آینده (`SupportsFaceRecognition`، `SupportsLivenessCheck`، `SupportsFingerprint`) بدون ذخیره هیچ داده خام بیومتریک. |
| `attendance_records` | رکورد اصلی تردد کارمند (`EmployeeId + AttendanceDateIran`)، زمان‌های رسمی UTC سرور (`CheckInUtc`، `CheckOutUtc`)، زمان ادعایی آفلاین دستگاه، وضعیت (`Open`، `Completed`، `Incomplete`، `PendingManagerApproval`، `Corrected`، `Rejected`)، پرچم تردد ناقص، مشخصات ثبت موقت سرپرست، تصمیم مدیر کل و فیلدهای آماده اتصال به شیفت (`AssignedShiftId`، `ShiftLinkStatus = Unassigned`). |
| `attendance_events` | دفتر کل کاملاً الحاقی (`Append-Only`) تمام رویدادهای ورود و خروج (آنلاین، آفلاین و موقت) با ایندکس یکتای `(EmployeeId, ClientEventId)` و `(EmployeeId, IdempotencyKey)`، ناحیه شبکه، IP حل‌شده، روش/نتیجه احراز و `RequestId`. |
| `attendance_sync_records` | ردیابی همگام‌سازی رویدادهای آفلاین با تفکیک دقیق `DeviceClaimedAtUtc` از `ServerReceivedAtUtc`، ایندکس یکتای `(EmployeeId, ClientEventId)`، شمارنده تلاش‌ها (`AttemptCount`) و وضعیت همگام‌سازی (`SyncedFromOffline`، `DuplicateIgnored`، `SyncRejected`). |
| `attendance_correction_requests` | درخواست‌های اصلاح تردد ثبت‌شده صرفاً توسط خود کارمند با مقادیر قبلی/پیشنهادی، دلیل الزامی، وضعیت (`Pending`، `Approved`، `Rejected`) و مشخصات مدیر کل تصمیم‌گیرنده. |
| `attendance_reviews` | دفتر کل کاملاً الحاقی (`Append-Only`) تصمیمات مدیران کل روی ترددهای موقت، درخواست‌های اصلاح و تعیین تکلیف ترددهای ناقص با ذخیره `PreviousStateJson` و `NewStateJson` در ستون‌های `jsonb`. |

---

## قوانین نگهداری سوابق، تغییرناپذیری و قطع همکاری

1. **حذف سخت ممنوع است:** حذف رکورد از جداول `employees`، `attendance_records`، `attendance_correction_requests` و `attendance_sync_records` در `AbresanDbContext.SaveChangesAsync` و همچنین توسط Triggerهای `trg_attendance_records_no_delete`، `trg_attendance_correction_requests_no_delete` و `trg_attendance_sync_records_no_delete` در PostgreSQL مسدود شده است.
2. **تغییرناپذیری دفاتر کل (`Append-Only`):** جداول `audit_logs`، `attendance_events` و `attendance_reviews` در سه لایه (نبود Endpoint ویرایش/حذف، کنترل `DbContext` و Triggerهای `trg_audit_logs_immutable`، `trg_attendance_events_immutable` و `trg_attendance_reviews_immutable` در PostgreSQL) در برابر هرگونه `UPDATE` یا `DELETE` محافظت می‌شوند.
3. **فرایند قطع همکاری (`POST /api/v1/employees/{id}/terminate`):** در یک تراکنش دیتابیس وضعیت کارمند به `Terminated` تغییر می‌کند، رکوردی در `employee_status_histories` ثبت می‌شود، حساب `User` مرتبط غیرفعال و تمام `RefreshTokens` او باطل می‌شوند و تمام سوابق پرسنلی و ترددها حفظ می‌گردند.

---

## دستورهای واقعی Migration

```bash
# اعمال تمام Migrationها (InitialCoreSchema + AddAttendanceModule) روی دیتابیس
dotnet ef database update \
  --project src/ABRESAN.Infrastructure/ABRESAN.Infrastructure.csproj \
  --startup-project src/ABRESAN.Api/ABRESAN.Api.csproj

# تولید اسکریپت SQL Idempotent برای استقرار Production
dotnet ef migrations script --idempotent \
  --project src/ABRESAN.Infrastructure/ABRESAN.Infrastructure.csproj \
  --startup-project src/ABRESAN.Api/ABRESAN.Api.csproj \
  --output migration_production.sql
```
