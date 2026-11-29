using System.Text.Json;
using ABRESAN.Application.Common;
using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Application.Common.Options;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Contracts;
using ABRESAN.Domain.Entities;
using ABRESAN.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ABRESAN.Application.Services;

public sealed class AttendanceService
{
    private const string DefaultUnassignedShiftNote =
        "شیفت کاری تخصیص داده نشده است؛ محاسبه ساعت کاری، تأخیر، غیبت یا اضافه‌کاری انجام نشده است.";

    private readonly IAbresanDbContext _db;
    private readonly IDateTimeProvider _clock;
    private readonly IAuditLogService _audit;
    private readonly ICurrentUserService _currentUser;
    private readonly AttendanceOptions _options;

    public AttendanceService(
        IAbresanDbContext db,
        IDateTimeProvider clock,
        IAuditLogService audit,
        ICurrentUserService currentUser,
        IOptions<AttendanceOptions> options)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _currentUser = currentUser;
        _options = options.Value;
    }

    public async Task<Result<AttendancePunchResponse>> CheckInAsync(
        AttendancePunchRequest request,
        CancellationToken ct = default)
    {
        return await ProcessRealtimePunchAsync(AttendanceEventType.CheckIn, request, ct);
    }

    public async Task<Result<AttendancePunchResponse>> CheckOutAsync(
        AttendancePunchRequest request,
        CancellationToken ct = default)
    {
        return await ProcessRealtimePunchAsync(AttendanceEventType.CheckOut, request, ct);
    }

    private async Task<Result<AttendancePunchResponse>> ProcessRealtimePunchAsync(
        AttendanceEventType eventType,
        AttendancePunchRequest request,
        CancellationToken ct)
    {
        var employeeResult = await ResolveAuthenticatedActiveEmployeeAsync(ct);
        if (employeeResult.IsFailure)
        {
            return Result.Failure<AttendancePunchResponse>(employeeResult.Error);
        }

        var employee = employeeResult.Value!;
        var network = _currentUser.NetworkEvaluation;

        // Enforce Factory LAN restriction for standard employee check-in / check-out.
        if (!network.IsAllowedForStandardAttendance)
        {
            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "ATTENDANCE_NETWORK_DENIED",
                EntityName: nameof(AttendanceEvent),
                RecordId: employee.Id.ToString(),
                NewValues: new
                {
                    employee.Id,
                    employee.PersonnelCode,
                    EventType = eventType.ToString(),
                    NetworkZone = network.Zone.ToString(),
                    ClientIp = network.ResolvedClientIp?.ToString(),
                    network.IsViaTrustedProxy,
                    network.ReasonCode,
                    RequestId = _currentUser.RequestId
                },
                Reason: "تلاش برای ثبت تردد از خارج از شبکه مجاز کارخانه مسدود شد.",
                IsSecurityEvent: true,
                StatusCode: 403), ct);

            return Result.Failure<AttendancePunchResponse>(
                new Error(
                    "attendance.network_forbidden",
                    "ثبت ورود و خروج عادی فقط از طریق شبکه داخلی مجاز کارخانه امکان‌پذیر است.",
                    ErrorType.Forbidden));
        }

        // Honest biometric readiness check: never fabricate biometric verification results.
        var verificationCheck = EvaluateVerificationMethod(request.VerificationMethod);
        if (verificationCheck.IsFailure)
        {
            return Result.Failure<AttendancePunchResponse>(verificationCheck.Error);
        }

        var verificationOutcome = verificationCheck.Value;
        var idempotencyKey = request.IdempotencyKey.Trim();
        var clientEventId = string.IsNullOrWhiteSpace(request.ClientEventId)
            ? idempotencyKey
            : request.ClientEventId.Trim();

        AuditEntryInput? auditToWrite = null;
        AuditEntryInput? incompleteFlagAudit = null;

        Result<AttendancePunchResponse> txResult;
        try
        {
            txResult = await _db.ExecuteInTransactionAsync(async innerCt =>
            {
                // Serialize concurrent punch operations for the same employee at the PostgreSQL transaction level.
                await _db.AcquireEmployeeAttendanceLockAsync(employee.Id, innerCt);

                var now = _clock.UtcNow;
                var todayIran = IranTimeZoneHelper.GetIranDate(now);

            // 1. Idempotency check: prevent duplicate events on network retries.
            var existingEvent = await _db.AttendanceEvents
                .Include(e => e.AttendanceRecord)
                .FirstOrDefaultAsync(e =>
                    e.EmployeeId == employee.Id &&
                    (e.IdempotencyKey == idempotencyKey || e.ClientEventId == clientEventId),
                    innerCt);

            if (existingEvent is not null)
            {
                if (existingEvent.EventType != eventType)
                {
                    return Result.Failure<AttendancePunchResponse>(
                        new Error(
                            "attendance.idempotency_conflict",
                            "شناسه یکتای عملیات قبلاً برای نوع تردد دیگری استفاده شده است.",
                            ErrorType.Conflict));
                }

                return Result.Success(BuildPunchResponse(employee, existingEvent.AttendanceRecord, existingEvent, isDuplicateReplay: true));
            }

            // 2. Optional authorized attendance device lookup.
            var deviceResult = await ResolveAuthorizedDeviceAsync(request.DeviceCode, now, innerCt);
            if (deviceResult.IsFailure)
            {
                return Result.Failure<AttendancePunchResponse>(deviceResult.Error);
            }

            var device = deviceResult.Value;

            // 3. Enforce duplicate-punch cooldown for rapid double-tap protection with different keys.
            if (_options.DuplicatePunchCooldownSeconds > 0)
            {
                var cooldownCutoff = now.AddSeconds(-_options.DuplicatePunchCooldownSeconds);
                var hasRecentSameType = await _db.AttendanceEvents.AnyAsync(e =>
                    e.EmployeeId == employee.Id &&
                    e.EventType == eventType &&
                    e.ServerRecordedAtUtc >= cooldownCutoff,
                    innerCt);

                if (hasRecentSameType)
                {
                    return Result.Failure<AttendancePunchResponse>(
                        new Error(
                            "attendance.duplicate_punch_cooldown",
                            "تردد تکراری در بازه زمانی بسیار کوتاه مجاز نیست.",
                            ErrorType.Conflict));
                }
            }

            // 4. Inspect latest open attendance record for this employee.
            var openRecord = await _db.AttendanceRecords
                .Where(r => r.EmployeeId == employee.Id && r.Status == AttendanceRecordStatus.Open)
                .OrderByDescending(r => r.CheckInUtc)
                .FirstOrDefaultAsync(innerCt);

            AttendanceRecord targetRecord;
            AttendanceEvent punchEvent;

            if (eventType == AttendanceEventType.CheckIn)
            {
                if (openRecord is not null)
                {
                    if (IsRecordOverdueForIncomplete(openRecord, now, todayIran))
                    {
                        // Flag stale previous open check-in as Incomplete and flush BEFORE inserting the new Open record
                        // so PostgreSQL partial unique index UX_attendance_records_single_open_per_employee stays satisfied.
                        FlagRecordAsIncomplete(openRecord, now);
                        await _db.SaveChangesAsync(innerCt);
                        incompleteFlagAudit = BuildIncompleteFlagAudit(employee, openRecord, now);
                    }
                    else
                    {
                        return Result.Failure<AttendancePunchResponse>(
                            new Error(
                                "attendance.duplicate_checkin",
                                "ورود باز برای شما ثبت شده است و پیش از ثبت ورود جدید باید خروج ثبت شود.",
                                ErrorType.Conflict));
                    }
                }

                targetRecord = new AttendanceRecord
                {
                    EmployeeId = employee.Id,
                    AttendanceDateIran = todayIran,
                    CheckInUtc = now,
                    Status = AttendanceRecordStatus.Open,
                    SourceType = AttendanceSourceType.EmployeeMobileApp,
                    SyncStatus = AttendanceSyncStatus.SyncedRealtime,
                    ShiftLinkStatus = ShiftLinkStatus.Unassigned,
                    ShiftEvaluationNote = DefaultUnassignedShiftNote,
                    CreatedAtUtc = now
                };

                _db.AttendanceRecords.Add(targetRecord);

                punchEvent = CreateAttendanceEvent(
                    targetRecord,
                    employee.Id,
                    device,
                    AttendanceEventType.CheckIn,
                    AttendanceSourceType.EmployeeMobileApp,
                    clientEventId,
                    idempotencyKey,
                    now,
                    deviceClaimedAtUtc: null,
                    network,
                    request.VerificationMethod,
                    verificationOutcome,
                    AttendanceSyncStatus.SyncedRealtime,
                    request.Notes);

                _db.AttendanceEvents.Add(punchEvent);
            }
            else
            {
                if (openRecord is null)
                {
                    var hasCompletedToday = await _db.AttendanceRecords.AnyAsync(r =>
                        r.EmployeeId == employee.Id &&
                        r.AttendanceDateIran == todayIran &&
                        (r.Status == AttendanceRecordStatus.Completed || r.Status == AttendanceRecordStatus.Corrected),
                        innerCt);

                    return Result.Failure<AttendancePunchResponse>(
                        new Error(
                            hasCompletedToday ? "attendance.duplicate_checkout" : "attendance.no_open_checkin",
                            hasCompletedToday
                                ? "خروج شما قبلاً ثبت شده است و ورود بازی برای ثبت خروج وجود ندارد."
                                : "رکورد ورود فعالی برای ثبت خروج یافت نشد.",
                            ErrorType.Conflict));
                }

                if (IsRecordOverdueForIncomplete(openRecord, now, todayIran))
                {
                    // Do not silently auto-close a stale multi-day record; flag as Incomplete for manager review.
                    FlagRecordAsIncomplete(openRecord, now);
                    await _db.SaveChangesAsync(innerCt);

                    incompleteFlagAudit = BuildIncompleteFlagAudit(employee, openRecord, now);
                    return Result.Failure<AttendancePunchResponse>(
                        new Error(
                            "attendance.open_record_incomplete",
                            "به دلیل گذشت بیش از حد مجاز از زمان ورود، تردد قبلی به عنوان تردد ناقص علامت‌گذاری شد و نیازمند بررسی مدیر کل است.",
                            ErrorType.Conflict));
                }

                if (openRecord.CheckInUtc.HasValue && now <= openRecord.CheckInUtc.Value)
                {
                    return Result.Failure<AttendancePunchResponse>(
                        new Error(
                            "attendance.checkout_before_checkin",
                            "زمان خروج نمی‌تواند پیش از زمان ورود باشد.",
                            ErrorType.Conflict));
                }

                openRecord.CheckOutUtc = now;
                openRecord.Status = AttendanceRecordStatus.Completed;
                openRecord.UpdatedAtUtc = now;
                targetRecord = openRecord;

                punchEvent = CreateAttendanceEvent(
                    targetRecord,
                    employee.Id,
                    device,
                    AttendanceEventType.CheckOut,
                    AttendanceSourceType.EmployeeMobileApp,
                    clientEventId,
                    idempotencyKey,
                    now,
                    deviceClaimedAtUtc: null,
                    network,
                    request.VerificationMethod,
                    verificationOutcome,
                    AttendanceSyncStatus.SyncedRealtime,
                    request.Notes);

                _db.AttendanceEvents.Add(punchEvent);
            }

            await _db.SaveChangesAsync(innerCt);

            auditToWrite = new AuditEntryInput(
                ActionType: eventType == AttendanceEventType.CheckIn ? "ATTENDANCE_CHECK_IN" : "ATTENDANCE_CHECK_OUT",
                EntityName: nameof(AttendanceRecord),
                RecordId: targetRecord.Id.ToString(),
                NewValues: new
                {
                    targetRecord.Id,
                    AttendanceEventId = punchEvent.Id,
                    EmployeeId = employee.Id,
                    employee.PersonnelCode,
                    EventType = eventType.ToString(),
                    RecordStatus = targetRecord.Status.ToString(),
                    ServerRecordedAtUtc = now,
                    ServerRecordedAtIran = IranTimeZoneHelper.FormatIranDisplay(now),
                    DeviceId = device?.Id,
                    DeviceCode = device?.DeviceCode,
                    NetworkZone = network.Zone.ToString(),
                    ClientIp = network.ResolvedClientIp?.ToString(),
                    VerificationMethod = punchEvent.VerificationMethod.ToString(),
                    VerificationOutcome = punchEvent.VerificationOutcome.ToString(),
                    SyncStatus = punchEvent.SyncStatus.ToString(),
                    ShiftLinkStatus = targetRecord.ShiftLinkStatus.ToString(),
                    RequestId = _currentUser.RequestId
                },
                StatusCode: eventType == AttendanceEventType.CheckIn ? 201 : 200);

            return Result.Success(BuildPunchResponse(employee, targetRecord, punchEvent, isDuplicateReplay: false));
            }, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            // Defense-in-depth fallback if a concurrent race ever reaches PostgreSQL unique constraints.
            var committedEvent = await _db.AttendanceEvents
                .AsNoTracking()
                .Include(e => e.AttendanceRecord)
                .FirstOrDefaultAsync(e =>
                    e.EmployeeId == employee.Id &&
                    (e.IdempotencyKey == idempotencyKey || e.ClientEventId == clientEventId),
                    ct);

            if (committedEvent is not null)
            {
                if (committedEvent.EventType != eventType)
                {
                    return Result.Failure<AttendancePunchResponse>(
                        new Error(
                            "attendance.idempotency_conflict",
                            "شناسه یکتای عملیات قبلاً برای نوع تردد دیگری استفاده شده است.",
                            ErrorType.Conflict));
                }

                return Result.Success(BuildPunchResponse(employee, committedEvent.AttendanceRecord, committedEvent, isDuplicateReplay: true));
            }

            return Result.Failure<AttendancePunchResponse>(
                new Error(
                    "attendance.duplicate_checkin",
                    "ورود باز برای شما ثبت شده است و پیش از ثبت ورود جدید باید خروج ثبت شود.",
                    ErrorType.Conflict));
        }

        if (incompleteFlagAudit is not null)
        {
            await _audit.WriteAsync(incompleteFlagAudit, ct);
        }

        if (txResult.IsSuccess && auditToWrite is not null)
        {
            await _audit.WriteAsync(auditToWrite, ct);
        }

        return txResult;
    }

    public async Task<Result<OfflineAttendanceSyncResponse>> SyncOfflineEventsAsync(
        OfflineAttendanceSyncRequest request,
        CancellationToken ct = default)
    {
        var employeeResult = await ResolveAuthenticatedActiveEmployeeAsync(ct);
        if (employeeResult.IsFailure)
        {
            return Result.Failure<OfflineAttendanceSyncResponse>(employeeResult.Error);
        }

        var employee = employeeResult.Value!;
        var network = _currentUser.NetworkEvaluation;

        if (!network.IsAllowedForStandardAttendance)
        {
            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "ATTENDANCE_OFFLINE_SYNC_NETWORK_DENIED",
                EntityName: nameof(AttendanceSyncRecord),
                RecordId: employee.Id.ToString(),
                NewValues: new
                {
                    employee.Id,
                    employee.PersonnelCode,
                    EventCount = request.Events.Count,
                    NetworkZone = network.Zone.ToString(),
                    ClientIp = network.ResolvedClientIp?.ToString(),
                    network.ReasonCode,
                    RequestId = _currentUser.RequestId
                },
                Reason: "همگام‌سازی رویدادهای آفلاین از خارج از شبکه مجاز کارخانه مسدود شد.",
                IsSecurityEvent: true,
                StatusCode: 403), ct);

            return Result.Failure<OfflineAttendanceSyncResponse>(
                new Error(
                    "attendance.network_forbidden",
                    "همگام‌سازی رویدادهای آفلاین فقط از طریق شبکه داخلی مجاز کارخانه امکان‌پذیر است.",
                    ErrorType.Forbidden));
        }

        if (request.Events.Count > _options.MaxOfflineSyncBatchSize)
        {
            return Result.Failure<OfflineAttendanceSyncResponse>(
                new Error(
                    "attendance.sync_batch_too_large",
                    $"حداکثر تعداد رویداد قابل همگام‌سازی در هر درخواست {_options.MaxOfflineSyncBatchSize} عدد است.",
                    ErrorType.Validation));
        }

        var now = _clock.UtcNow;
        var orderedItems = request.Events
            .OrderBy(e => e.DeviceClaimedAtUtc)
            .ToList();

        var results = new List<OfflineAttendanceSyncItemResult>(orderedItems.Count);
        var syncedCount = 0;
        var duplicateCount = 0;
        var rejectedCount = 0;

        var txResult = await _db.ExecuteInTransactionAsync(async innerCt =>
        {
            results.Clear();
            syncedCount = 0;
            duplicateCount = 0;
            rejectedCount = 0;

            await _db.AcquireEmployeeAttendanceLockAsync(employee.Id, innerCt);

            foreach (var item in orderedItems)
            {
                var clientEventId = item.ClientEventId.Trim();
                var idempotencyKey = item.IdempotencyKey.Trim();
                var claimedUtc = item.DeviceClaimedAtUtc.ToUniversalTime();

                // 1. Deduplication check against prior sync records for this employee.
                var existingSync = await _db.AttendanceSyncRecords
                    .Include(s => s.AttendanceEvent)
                    .FirstOrDefaultAsync(s =>
                        s.EmployeeId == employee.Id &&
                        s.ClientEventId == clientEventId,
                        innerCt);

                if (existingSync is not null)
                {
                    existingSync.AttemptCount += 1;
                    existingSync.LastAttemptAtUtc = now;
                    existingSync.UpdatedAtUtc = now;

                    duplicateCount++;
                    results.Add(new OfflineAttendanceSyncItemResult(
                        ClientEventId: clientEventId,
                        IdempotencyKey: idempotencyKey,
                        EventType: item.EventType,
                        SyncStatus: AttendanceSyncStatus.DuplicateIgnored,
                        IsDuplicate: true,
                        AttemptCount: existingSync.AttemptCount,
                        DeviceClaimedAtUtc: existingSync.DeviceClaimedAtUtc,
                        DeviceClaimedAtIran: IranTimeZoneHelper.FormatIranDisplay(existingSync.DeviceClaimedAtUtc)!,
                        ServerReceivedAtUtc: existingSync.ServerReceivedAtUtc,
                        ServerReceivedAtIran: IranTimeZoneHelper.FormatIranDisplay(existingSync.ServerReceivedAtUtc)!,
                        AttendanceRecordId: existingSync.AttendanceEvent?.AttendanceRecordId,
                        AttendanceEventId: existingSync.AttendanceEventId,
                        RejectionReason: existingSync.RejectionReason));
                    continue;
                }

                // 2. Also check if already recorded online with the same ClientEventId or IdempotencyKey.
                var existingEvent = await _db.AttendanceEvents
                    .FirstOrDefaultAsync(e =>
                        e.EmployeeId == employee.Id &&
                        (e.ClientEventId == clientEventId || e.IdempotencyKey == idempotencyKey),
                        innerCt);

                if (existingEvent is not null)
                {
                    var dupSync = new AttendanceSyncRecord
                    {
                        EmployeeId = employee.Id,
                        AttendanceDeviceId = existingEvent.AttendanceDeviceId,
                        AttendanceEventId = existingEvent.Id,
                        ClientEventId = clientEventId,
                        IdempotencyKey = idempotencyKey,
                        EventType = item.EventType,
                        DeviceClaimedAtUtc = claimedUtc,
                        ServerReceivedAtUtc = now,
                        SyncStatus = AttendanceSyncStatus.DuplicateIgnored,
                        AttemptCount = 2,
                        LastAttemptAtUtc = now,
                        NetworkZoneAtSync = network.Zone,
                        ResolvedClientIpAtSync = network.ResolvedClientIp?.ToString(),
                        RequestId = _currentUser.RequestId,
                        CreatedAtUtc = now
                    };

                    _db.AttendanceSyncRecords.Add(dupSync);
                    duplicateCount++;

                    results.Add(new OfflineAttendanceSyncItemResult(
                        ClientEventId: clientEventId,
                        IdempotencyKey: idempotencyKey,
                        EventType: item.EventType,
                        SyncStatus: AttendanceSyncStatus.DuplicateIgnored,
                        IsDuplicate: true,
                        AttemptCount: 2,
                        DeviceClaimedAtUtc: claimedUtc,
                        DeviceClaimedAtIran: IranTimeZoneHelper.FormatIranDisplay(claimedUtc)!,
                        ServerReceivedAtUtc: now,
                        ServerReceivedAtIran: IranTimeZoneHelper.FormatIranDisplay(now)!,
                        AttendanceRecordId: existingEvent.AttendanceRecordId,
                        AttendanceEventId: existingEvent.Id,
                        RejectionReason: null));
                    continue;
                }

                // 3. Validate claimed timestamp bounds & verification readiness.
                string? rejectionReason = null;
                var verificationCheck = EvaluateVerificationMethod(item.VerificationMethod);
                if (verificationCheck.IsFailure)
                {
                    rejectionReason = verificationCheck.Error.Message;
                }
                else if (claimedUtc > now.AddMinutes(5))
                {
                    rejectionReason = "زمان ادعایی دستگاه در آینده است و قابل پذیرش نیست.";
                }
                else if (claimedUtc < now.AddDays(-_options.MaxOfflineEventAgeDays))
                {
                    rejectionReason = $"زمان ادعایی رویداد آفلاین قدیمی‌تر از حد مجاز ({_options.MaxOfflineEventAgeDays} روز) است.";
                }

                AttendanceDevice? device = null;
                if (rejectionReason is null)
                {
                    var deviceResult = await ResolveAuthorizedDeviceAsync(item.DeviceCode, now, innerCt);
                    if (deviceResult.IsFailure)
                    {
                        rejectionReason = deviceResult.Error.Message;
                    }
                    else
                    {
                        device = deviceResult.Value;
                    }
                }

                AttendanceRecord? linkedRecord = null;
                AttendanceEvent? createdEvent = null;

                if (rejectionReason is null)
                {
                    var serverDateIran = IranTimeZoneHelper.GetIranDate(now);
                    var openRecord = await _db.AttendanceRecords
                        .Where(r => r.EmployeeId == employee.Id && r.Status == AttendanceRecordStatus.Open)
                        .OrderByDescending(r => r.CheckInUtc)
                        .FirstOrDefaultAsync(innerCt);

                    if (item.EventType == AttendanceEventType.CheckIn)
                    {
                        if (openRecord is not null)
                        {
                            if (IsRecordOverdueForIncomplete(openRecord, now, serverDateIran))
                            {
                                FlagRecordAsIncomplete(openRecord, now);
                                await _db.SaveChangesAsync(innerCt);
                            }
                            else
                            {
                                rejectionReason = "ورود باز قبلی هنوز بسته نشده است؛ امکان ثبت ورود آفلاین تکراری وجود ندارد.";
                            }
                        }

                        if (rejectionReason is null)
                        {
                            linkedRecord = new AttendanceRecord
                            {
                                EmployeeId = employee.Id,
                                AttendanceDateIran = serverDateIran,
                                CheckInUtc = now,
                                CheckInClaimedDeviceUtc = claimedUtc,
                                Status = AttendanceRecordStatus.Open,
                                SourceType = AttendanceSourceType.OfflineMobileSync,
                                SyncStatus = AttendanceSyncStatus.SyncedFromOffline,
                                ShiftLinkStatus = ShiftLinkStatus.Unassigned,
                                ShiftEvaluationNote = DefaultUnassignedShiftNote,
                                CreatedAtUtc = now
                            };
                            _db.AttendanceRecords.Add(linkedRecord);

                            createdEvent = CreateAttendanceEvent(
                                linkedRecord,
                                employee.Id,
                                device,
                                AttendanceEventType.CheckIn,
                                AttendanceSourceType.OfflineMobileSync,
                                clientEventId,
                                idempotencyKey,
                                serverRecordedAtUtc: now,
                                deviceClaimedAtUtc: claimedUtc,
                                network,
                                item.VerificationMethod,
                                verificationCheck.Value,
                                AttendanceSyncStatus.SyncedFromOffline,
                                item.Notes);
                            _db.AttendanceEvents.Add(createdEvent);
                        }
                    }
                    else
                    {
                        if (openRecord is null)
                        {
                            rejectionReason = "ورود فعالی برای ثبت خروج آفلاین یافت نشد.";
                        }
                        else if (openRecord.CheckInUtc.HasValue && now < openRecord.CheckInUtc.Value)
                        {
                            rejectionReason = "زمان دریافت سرور برای خروج نمی‌تواند پیش از زمان ورود باشد.";
                        }
                        else
                        {
                            openRecord.CheckOutUtc = now;
                            openRecord.CheckOutClaimedDeviceUtc = claimedUtc;
                            openRecord.Status = AttendanceRecordStatus.Completed;
                            openRecord.SyncStatus = AttendanceSyncStatus.SyncedFromOffline;
                            openRecord.UpdatedAtUtc = now;
                            linkedRecord = openRecord;

                            createdEvent = CreateAttendanceEvent(
                                openRecord,
                                employee.Id,
                                device,
                                AttendanceEventType.CheckOut,
                                AttendanceSourceType.OfflineMobileSync,
                                clientEventId,
                                idempotencyKey,
                                serverRecordedAtUtc: now,
                                deviceClaimedAtUtc: claimedUtc,
                                network,
                                item.VerificationMethod,
                                verificationCheck.Value,
                                AttendanceSyncStatus.SyncedFromOffline,
                                item.Notes);
                            _db.AttendanceEvents.Add(createdEvent);
                        }
                    }
                }

                var syncStatus = rejectionReason is null
                    ? AttendanceSyncStatus.SyncedFromOffline
                    : AttendanceSyncStatus.SyncRejected;

                var syncRecord = new AttendanceSyncRecord
                {
                    EmployeeId = employee.Id,
                    AttendanceDeviceId = device?.Id,
                    AttendanceEvent = createdEvent,
                    ClientEventId = clientEventId,
                    IdempotencyKey = idempotencyKey,
                    EventType = item.EventType,
                    DeviceClaimedAtUtc = claimedUtc,
                    ServerReceivedAtUtc = now,
                    SyncStatus = syncStatus,
                    AttemptCount = 1,
                    LastAttemptAtUtc = now,
                    RejectionReason = rejectionReason,
                    NetworkZoneAtSync = network.Zone,
                    ResolvedClientIpAtSync = network.ResolvedClientIp?.ToString(),
                    RequestId = _currentUser.RequestId,
                    CreatedAtUtc = now
                };

                _db.AttendanceSyncRecords.Add(syncRecord);

                // Flush per-item inside the transaction so subsequent items in the same batch see open/closed state and deduplication!
                await _db.SaveChangesAsync(innerCt);

                if (syncStatus == AttendanceSyncStatus.SyncedFromOffline)
                {
                    syncedCount++;
                }
                else
                {
                    rejectedCount++;
                }

                results.Add(new OfflineAttendanceSyncItemResult(
                    ClientEventId: clientEventId,
                    IdempotencyKey: idempotencyKey,
                    EventType: item.EventType,
                    SyncStatus: syncStatus,
                    IsDuplicate: false,
                    AttemptCount: 1,
                    DeviceClaimedAtUtc: claimedUtc,
                    DeviceClaimedAtIran: IranTimeZoneHelper.FormatIranDisplay(claimedUtc)!,
                    ServerReceivedAtUtc: now,
                    ServerReceivedAtIran: IranTimeZoneHelper.FormatIranDisplay(now)!,
                    AttendanceRecordId: linkedRecord?.Id,
                    AttendanceEventId: createdEvent?.Id,
                    RejectionReason: rejectionReason));
            }

            return Result.Success();
        }, ct);

        if (txResult.IsFailure)
        {
            return Result.Failure<OfflineAttendanceSyncResponse>(txResult.Error);
        }

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "ATTENDANCE_OFFLINE_SYNC_PROCESSED",
            EntityName: nameof(AttendanceSyncRecord),
            RecordId: employee.Id.ToString(),
            NewValues: new
            {
                EmployeeId = employee.Id,
                employee.PersonnelCode,
                TotalReceived = orderedItems.Count,
                SyncedCount = syncedCount,
                DuplicateIgnoredCount = duplicateCount,
                RejectedCount = rejectedCount,
                ServerProcessedAtUtc = now,
                NetworkZone = network.Zone.ToString(),
                ClientIp = network.ResolvedClientIp?.ToString(),
                RequestId = _currentUser.RequestId
            },
            StatusCode: 200), ct);

        return Result.Success(new OfflineAttendanceSyncResponse(
            TotalReceived: orderedItems.Count,
            SyncedCount: syncedCount,
            DuplicateIgnoredCount: duplicateCount,
            RejectedCount: rejectedCount,
            ServerProcessedAtUtc: now,
            ServerProcessedAtIran: IranTimeZoneHelper.FormatIranDisplay(now)!,
            NetworkZone: network.Zone,
            RequestId: _currentUser.RequestId,
            Results: results));
    }

    public async Task<Result<PagedResult<AttendanceRecordSummaryDto>>> GetMyAttendanceAsync(
        PaginationQuery pagination,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        AttendanceRecordStatus? status = null,
        CancellationToken ct = default)
    {
        var employeeResult = await ResolveAuthenticatedEmployeeAnyStatusAsync(ct);
        if (employeeResult.IsFailure)
        {
            return Result.Failure<PagedResult<AttendanceRecordSummaryDto>>(employeeResult.Error);
        }

        return await QueryRecordsInternalAsync(
            pagination,
            forcedEmployeeId: employeeResult.Value!.Id,
            filterEmployeeId: null,
            departmentId: null,
            fromDate: fromDate,
            toDate: toDate,
            status: status,
            onlyIncomplete: false,
            ct: ct);
    }

    public async Task<Result<PagedResult<AttendanceRecordSummaryDto>>> GetAttendanceRecordsAsync(
        PaginationQuery pagination,
        Guid? employeeId = null,
        Guid? departmentId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        AttendanceRecordStatus? status = null,
        CancellationToken ct = default)
    {
        return await QueryRecordsInternalAsync(
            pagination,
            forcedEmployeeId: null,
            filterEmployeeId: employeeId,
            departmentId: departmentId,
            fromDate: fromDate,
            toDate: toDate,
            status: status,
            onlyIncomplete: false,
            ct: ct);
    }

    public async Task<Result<PagedResult<AttendanceRecordSummaryDto>>> GetIncompleteAttendanceAsync(
        PaginationQuery pagination,
        Guid? departmentId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<PagedResult<AttendanceRecordSummaryDto>>(
                new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        if (!_currentUser.HasPermission(SystemPermissions.AttendanceReadReports) &&
            !_currentUser.HasPermission(SystemPermissions.AttendanceReadUnit))
        {
            return Result.Failure<PagedResult<AttendanceRecordSummaryDto>>(
                new Error("attendance.forbidden", "مجوز مشاهده فهرست ترددهای ناقص را ندارید.", ErrorType.Forbidden));
        }

        // Proactively detect & flag overdue open check-ins as Incomplete (NEVER auto-complete or delete).
        await DetectAndFlagOverdueOpenRecordsAsync(ct);

        return await QueryRecordsInternalAsync(
            pagination,
            forcedEmployeeId: null,
            filterEmployeeId: null,
            departmentId: departmentId,
            fromDate: fromDate,
            toDate: toDate,
            status: null,
            onlyIncomplete: true,
            ct: ct);
    }

    public async Task<Result<AttendanceRecordDetailDto>> GetAttendanceRecordByIdAsync(
        Guid recordId,
        CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<AttendanceRecordDetailDto>(
                new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var record = await QueryRecordDetails().FirstOrDefaultAsync(r => r.Id == recordId, ct);
        if (record is null)
        {
            return Result.Failure<AttendanceRecordDetailDto>(
                new Error("attendance.not_found", "رکورد حضور و غیاب یافت نشد.", ErrorType.NotFound));
        }

        var canAccess = await CanCurrentUserAccessEmployeeRecordAsync(record.Employee, ct);
        if (!canAccess)
        {
            return Result.Failure<AttendanceRecordDetailDto>(
                new Error("attendance.forbidden", "دسترسی به رکورد تردد سایر کارکنان مجاز نیست.", ErrorType.Forbidden));
        }

        return Result.Success(MapDetail(record));
    }

    public async Task<Result<AttendanceCorrectionRequestDto>> CreateCorrectionRequestAsync(
        CreateAttendanceCorrectionRequest request,
        CancellationToken ct = default)
    {
        var employeeResult = await ResolveAuthenticatedEmployeeAnyStatusAsync(ct);
        if (employeeResult.IsFailure)
        {
            return Result.Failure<AttendanceCorrectionRequestDto>(employeeResult.Error);
        }

        var employee = employeeResult.Value!;

        var record = await _db.AttendanceRecords
            .Include(r => r.Employee)
            .FirstOrDefaultAsync(r => r.Id == request.AttendanceRecordId, ct);

        if (record is null)
        {
            return Result.Failure<AttendanceCorrectionRequestDto>(
                new Error("attendance.not_found", "رکورد تردد مورد نظر یافت نشد.", ErrorType.NotFound));
        }

        // Strict employee isolation: an employee can ONLY request correction on their OWN attendance record.
        if (record.EmployeeId != employee.Id)
        {
            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "ATTENDANCE_CORRECTION_FORBIDDEN_OTHER_EMPLOYEE",
                EntityName: nameof(AttendanceCorrectionRequest),
                RecordId: record.Id.ToString(),
                NewValues: new
                {
                    AttemptedByEmployeeId = employee.Id,
                    TargetEmployeeId = record.EmployeeId,
                    TargetRecordId = record.Id
                },
                Reason: "تلاش برای ثبت درخواست اصلاح روی رکورد تردد کارمند دیگر مسدود شد.",
                IsSecurityEvent: true,
                StatusCode: 403), ct);

            return Result.Failure<AttendanceCorrectionRequestDto>(
                new Error("attendance.correction_own_record_only", "کارمند فقط مجاز به ثبت درخواست اصلاح برای ترددهای خود است.", ErrorType.Forbidden));
        }

        if (record.Status == AttendanceRecordStatus.Rejected)
        {
            return Result.Failure<AttendanceCorrectionRequestDto>(
                new Error("attendance.correction_rejected_record", "برای رکورد رد شده امکان ثبت درخواست اصلاح وجود ندارد.", ErrorType.Conflict));
        }

        var hasPending = await _db.AttendanceCorrectionRequests.AnyAsync(
            c => c.AttendanceRecordId == record.Id && c.Status == AttendanceCorrectionStatus.Pending,
            ct);

        if (hasPending)
        {
            return Result.Failure<AttendanceCorrectionRequestDto>(
                new Error("attendance.correction_already_pending", "یک درخواست اصلاح در انتظار بررسی برای این رکورد ثبت شده است.", ErrorType.Conflict));
        }

        var effectiveCheckIn = request.ProposedCheckInUtc?.ToUniversalTime() ?? record.CheckInUtc;
        var effectiveCheckOut = request.ProposedCheckOutUtc?.ToUniversalTime() ?? record.CheckOutUtc;

        if (effectiveCheckIn.HasValue && effectiveCheckOut.HasValue && effectiveCheckOut.Value <= effectiveCheckIn.Value)
        {
            return Result.Failure<AttendanceCorrectionRequestDto>(
                new Error("attendance.invalid_time_range", "زمان خروج پیشنهادی باید بعد از زمان ورود باشد.", ErrorType.Validation));
        }

        var now = _clock.UtcNow;
        var correction = new AttendanceCorrectionRequest
        {
            AttendanceRecordId = record.Id,
            EmployeeId = employee.Id,
            RequestedByUserId = _currentUser.UserId!.Value,
            OriginalCheckInUtc = record.CheckInUtc,
            OriginalCheckOutUtc = record.CheckOutUtc,
            ProposedCheckInUtc = request.ProposedCheckInUtc?.ToUniversalTime(),
            ProposedCheckOutUtc = request.ProposedCheckOutUtc?.ToUniversalTime(),
            Reason = request.Reason.Trim(),
            Status = AttendanceCorrectionStatus.Pending,
            RequestedAtUtc = now,
            CreatedAtUtc = now
        };

        _db.AttendanceCorrectionRequests.Add(correction);
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "ATTENDANCE_CORRECTION_REQUESTED",
            EntityName: nameof(AttendanceCorrectionRequest),
            RecordId: correction.Id.ToString(),
            OldValues: new
            {
                record.CheckInUtc,
                record.CheckOutUtc,
                Status = record.Status.ToString()
            },
            NewValues: new
            {
                CorrectionRequestId = correction.Id,
                record.Id,
                EmployeeId = employee.Id,
                employee.PersonnelCode,
                correction.ProposedCheckInUtc,
                correction.ProposedCheckOutUtc,
                Status = correction.Status.ToString(),
                RequestId = _currentUser.RequestId
            },
            Reason: correction.Reason,
            StatusCode: 201), ct);

        correction.AttendanceRecord = record;
        correction.Employee = employee;
        return Result.Success(MapCorrectionDto(correction));
    }

    public async Task<Result<PagedResult<AttendanceCorrectionRequestDto>>> GetCorrectionRequestsAsync(
        PaginationQuery pagination,
        AttendanceCorrectionStatus? status = null,
        Guid? employeeId = null,
        CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<PagedResult<AttendanceCorrectionRequestDto>>(
                new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var query = _db.AttendanceCorrectionRequests
            .AsNoTracking()
            .Include(c => c.Employee)
            .Include(c => c.AttendanceRecord)
            .AsQueryable();

        if (_currentUser.HasPermission(SystemPermissions.AttendanceReadReports))
        {
            if (employeeId.HasValue)
            {
                query = query.Where(c => c.EmployeeId == employeeId.Value);
            }
        }
        else if (_currentUser.HasPermission(SystemPermissions.AttendanceReadUnit))
        {
            var scope = await ResolveSupervisorScopeAsync(_currentUser.UserId.Value, ct);
            query = query.Where(c =>
                c.Employee.UserId == _currentUser.UserId.Value ||
                (c.Employee.DepartmentId.HasValue && scope.DepartmentIds.Contains(c.Employee.DepartmentId.Value)) ||
                (c.Employee.WorkGroupId.HasValue && scope.WorkGroupIds.Contains(c.Employee.WorkGroupId.Value)));

            if (employeeId.HasValue)
            {
                query = query.Where(c => c.EmployeeId == employeeId.Value);
            }
        }
        else if (_currentUser.HasPermission(SystemPermissions.AttendanceReadSelf))
        {
            query = query.Where(c => c.Employee.UserId == _currentUser.UserId.Value);
        }
        else
        {
            return Result.Failure<PagedResult<AttendanceCorrectionRequestDto>>(
                new Error("attendance.forbidden", "مجوز مشاهده درخواست‌های اصلاح تردد را ندارید.", ErrorType.Forbidden));
        }

        if (status.HasValue)
        {
            query = query.Where(c => c.Status == status.Value);
        }

        var totalCount = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(c => c.RequestedAtUtc)
            .Skip((pagination.NormalizedPage - 1) * pagination.NormalizedPageSize)
            .Take(pagination.NormalizedPageSize)
            .ToListAsync(ct);

        var mapped = items.Select(MapCorrectionDto).ToList();
        return Result.Success(new PagedResult<AttendanceCorrectionRequestDto>(
            mapped,
            pagination.NormalizedPage,
            pagination.NormalizedPageSize,
            totalCount));
    }

    /// <summary>
    /// General Manager review of an employee's attendance correction request.
    /// Approval by ANY ONE of the up-to-3 General Managers finalizes the update with complete audit history.
    /// </summary>
    public async Task<Result<AttendanceCorrectionRequestDto>> ReviewCorrectionRequestAsync(
        Guid correctionRequestId,
        AttendanceDecisionRequest request,
        CancellationToken ct = default)
    {
        var managerGate = await EnforceGeneralManagerApprovalGateAsync("ATTENDANCE_CORRECTION_REVIEW", correctionRequestId.ToString(), ct);
        if (managerGate.IsFailure)
        {
            return Result.Failure<AttendanceCorrectionRequestDto>(managerGate.Error);
        }

        var network = _currentUser.NetworkEvaluation;
        var comment = request.Comment.Trim();
        AuditEntryInput? auditToWrite = null;

        var txResult = await _db.ExecuteInTransactionAsync(async innerCt =>
        {
            var correction = await _db.AttendanceCorrectionRequests
                .Include(c => c.AttendanceRecord)
                .Include(c => c.Employee)
                .FirstOrDefaultAsync(c => c.Id == correctionRequestId, innerCt);

            if (correction is null)
            {
                return Result.Failure<AttendanceCorrectionRequestDto>(
                    new Error("attendance.correction_not_found", "درخواست اصلاح تردد یافت نشد.", ErrorType.NotFound));
            }

            if (correction.Status != AttendanceCorrectionStatus.Pending)
            {
                return Result.Failure<AttendanceCorrectionRequestDto>(
                    new Error("attendance.correction_already_decided", "این درخواست اصلاح قبلاً توسط مدیر کل بررسی و تعیین تکلیف شده است.", ErrorType.Conflict));
            }

            var now = _clock.UtcNow;
            var record = correction.AttendanceRecord;
            var previousState = new
            {
                record.AttendanceDateIran,
                record.CheckInUtc,
                record.CheckOutUtc,
                Status = record.Status.ToString(),
                record.IsIncompleteFlagged
            };

            correction.Status = request.Approve
                ? AttendanceCorrectionStatus.Approved
                : AttendanceCorrectionStatus.Rejected;
            correction.ReviewedByManagerUserId = _currentUser.UserId!.Value;
            correction.ReviewedByManagerUsername = _currentUser.Username ?? "general_manager";
            correction.ReviewedAtUtc = now;
            correction.ManagerComment = comment;
            correction.UpdatedAtUtc = now;

            if (request.Approve)
            {
                if (correction.ProposedCheckInUtc.HasValue)
                {
                    record.CheckInUtc = correction.ProposedCheckInUtc.Value;
                    record.AttendanceDateIran = IranTimeZoneHelper.GetIranDate(correction.ProposedCheckInUtc.Value);
                }

                if (correction.ProposedCheckOutUtc.HasValue)
                {
                    record.CheckOutUtc = correction.ProposedCheckOutUtc.Value;
                }

                if (record.CheckInUtc.HasValue && record.CheckOutUtc.HasValue && record.CheckOutUtc.Value <= record.CheckInUtc.Value)
                {
                    return Result.Failure<AttendanceCorrectionRequestDto>(
                        new Error("attendance.invalid_time_range", "زمان خروج پس از اعمال اصلاح نمی‌تواند قبل از زمان ورود باشد.", ErrorType.Conflict));
                }

                record.Status = AttendanceRecordStatus.Corrected;
                if (record.CheckInUtc.HasValue && record.CheckOutUtc.HasValue)
                {
                    record.IsIncompleteFlagged = false;
                }

                record.ApprovedByManagerUserId = _currentUser.UserId.Value;
                record.ManagerDecisionAtUtc = now;
                record.ManagerDecisionNotes = comment;
                record.UpdatedAtUtc = now;
            }

            var newState = new
            {
                record.AttendanceDateIran,
                record.CheckInUtc,
                record.CheckOutUtc,
                Status = record.Status.ToString(),
                record.IsIncompleteFlagged,
                CorrectionStatus = correction.Status.ToString()
            };

            var review = new AttendanceReview
            {
                AttendanceRecordId = record.Id,
                CorrectionRequestId = correction.Id,
                ReviewType = AttendanceReviewType.CorrectionRequestDecision,
                Decision = request.Approve ? AttendanceReviewDecision.Approved : AttendanceReviewDecision.Rejected,
                ReviewerUserId = _currentUser.UserId.Value,
                ReviewerUsername = _currentUser.Username ?? "general_manager",
                ReviewerRoleSnapshot = string.Join(",", _currentUser.Roles),
                Notes = comment,
                PreviousStateJson = JsonSerializer.Serialize(previousState),
                NewStateJson = JsonSerializer.Serialize(newState),
                ReviewedAtUtc = now,
                NetworkZone = network.Zone,
                ResolvedClientIp = network.ResolvedClientIp?.ToString(),
                RequestId = _currentUser.RequestId,
                CreatedAtUtc = now
            };

            _db.AttendanceReviews.Add(review);
            await _db.SaveChangesAsync(innerCt);

            auditToWrite = new AuditEntryInput(
                ActionType: request.Approve ? "ATTENDANCE_CORRECTION_APPROVED" : "ATTENDANCE_CORRECTION_REJECTED",
                EntityName: nameof(AttendanceRecord),
                RecordId: record.Id.ToString(),
                OldValues: previousState,
                NewValues: new
                {
                    record.Id,
                    CorrectionRequestId = correction.Id,
                    ReviewId = review.Id,
                    EmployeeId = correction.EmployeeId,
                    correction.Employee.PersonnelCode,
                    newState.AttendanceDateIran,
                    newState.CheckInUtc,
                    newState.CheckOutUtc,
                    newState.Status,
                    CorrectionStatus = correction.Status.ToString(),
                    ReviewedByManagerUserId = _currentUser.UserId.Value,
                    ReviewedByManagerUsername = _currentUser.Username,
                    ReviewedAtUtc = now,
                    NetworkZone = network.Zone.ToString(),
                    ClientIp = network.ResolvedClientIp?.ToString(),
                    RequestId = _currentUser.RequestId
                },
                Reason: $"درخواست: {correction.Reason} | نظر مدیر: {comment}",
                IsSecurityEvent: true,
                StatusCode: 200);

            return Result.Success(MapCorrectionDto(correction));
        }, ct);

        if (txResult.IsSuccess && auditToWrite is not null)
        {
            await _audit.WriteAsync(auditToWrite, ct);
        }

        return txResult;
    }

    public async Task<Result<AttendanceRecordDetailDto>> ResolveIncompleteAttendanceAsync(
        Guid recordId,
        ResolveIncompleteAttendanceRequest request,
        CancellationToken ct = default)
    {
        var managerGate = await EnforceGeneralManagerApprovalGateAsync("ATTENDANCE_INCOMPLETE_RESOLVE", recordId.ToString(), ct);
        if (managerGate.IsFailure)
        {
            return Result.Failure<AttendanceRecordDetailDto>(managerGate.Error);
        }

        var network = _currentUser.NetworkEvaluation;
        var comment = request.Comment.Trim();
        AuditEntryInput? auditToWrite = null;

        var txResult = await _db.ExecuteInTransactionAsync(async innerCt =>
        {
            var record = await _db.AttendanceRecords
                .Include(r => r.Employee)
                .FirstOrDefaultAsync(r => r.Id == recordId, innerCt);

            if (record is null)
            {
                return Result.Failure<Guid>(
                    new Error("attendance.not_found", "رکورد حضور و غیاب یافت نشد.", ErrorType.NotFound));
            }

            if (record.Status != AttendanceRecordStatus.Incomplete && !record.IsIncompleteFlagged)
            {
                return Result.Failure<Guid>(
                    new Error("attendance.not_incomplete", "این رکورد در وضعیت تردد ناقص قرار ندارد.", ErrorType.Conflict));
            }

            var now = _clock.UtcNow;
            var previousState = new
            {
                record.CheckInUtc,
                record.CheckOutUtc,
                Status = record.Status.ToString(),
                record.IsIncompleteFlagged
            };

            if (request.ResolvedCheckOutUtc.HasValue)
            {
                var resolvedOut = request.ResolvedCheckOutUtc.Value.ToUniversalTime();
                if (record.CheckInUtc.HasValue && resolvedOut <= record.CheckInUtc.Value)
                {
                    return Result.Failure<Guid>(
                        new Error("attendance.invalid_time_range", "زمان خروج تعیین‌شده توسط مدیر باید بعد از زمان ورود باشد.", ErrorType.Validation));
                }

                record.CheckOutUtc = resolvedOut;
                record.Status = AttendanceRecordStatus.Corrected;
                record.IsIncompleteFlagged = false;
            }
            else
            {
                // Manager reviewed and confirmed the record remains without checkout (documented, never auto-completed or deleted).
                record.Status = AttendanceRecordStatus.Incomplete;
                record.IsIncompleteFlagged = true;
            }

            record.ApprovedByManagerUserId = _currentUser.UserId!.Value;
            record.ManagerDecisionAtUtc = now;
            record.ManagerDecisionNotes = comment;
            record.UpdatedAtUtc = now;

            var newState = new
            {
                record.CheckInUtc,
                record.CheckOutUtc,
                Status = record.Status.ToString(),
                record.IsIncompleteFlagged
            };

            var review = new AttendanceReview
            {
                AttendanceRecordId = record.Id,
                ReviewType = AttendanceReviewType.IncompleteRecordResolution,
                Decision = AttendanceReviewDecision.Resolved,
                ReviewerUserId = _currentUser.UserId.Value,
                ReviewerUsername = _currentUser.Username ?? "general_manager",
                ReviewerRoleSnapshot = string.Join(",", _currentUser.Roles),
                Notes = comment,
                PreviousStateJson = JsonSerializer.Serialize(previousState),
                NewStateJson = JsonSerializer.Serialize(newState),
                ReviewedAtUtc = now,
                NetworkZone = network.Zone,
                ResolvedClientIp = network.ResolvedClientIp?.ToString(),
                RequestId = _currentUser.RequestId,
                CreatedAtUtc = now
            };

            _db.AttendanceReviews.Add(review);
            await _db.SaveChangesAsync(innerCt);

            auditToWrite = new AuditEntryInput(
                ActionType: "ATTENDANCE_INCOMPLETE_RESOLVED",
                EntityName: nameof(AttendanceRecord),
                RecordId: record.Id.ToString(),
                OldValues: previousState,
                NewValues: new
                {
                    record.Id,
                    ReviewId = review.Id,
                    EmployeeId = record.EmployeeId,
                    record.Employee.PersonnelCode,
                    newState.CheckInUtc,
                    newState.CheckOutUtc,
                    newState.Status,
                    newState.IsIncompleteFlagged,
                    ReviewedByManagerUserId = _currentUser.UserId.Value,
                    ReviewedByManagerUsername = _currentUser.Username,
                    ReviewedAtUtc = now,
                    RequestId = _currentUser.RequestId
                },
                Reason: comment,
                IsSecurityEvent: true,
                StatusCode: 200);

            return Result.Success(record.Id);
        }, ct);

        if (txResult.IsFailure)
        {
            return Result.Failure<AttendanceRecordDetailDto>(txResult.Error);
        }

        if (auditToWrite is not null)
        {
            await _audit.WriteAsync(auditToWrite, ct);
        }

        var reloaded = await QueryRecordDetails().FirstAsync(r => r.Id == txResult.Value, ct);
        return Result.Success(MapDetail(reloaded));
    }

    public async Task<Result<AttendanceRecordDetailDto>> RegisterTemporaryAttendanceAsync(
        SupervisorTemporaryAttendanceRequest request,
        CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<AttendanceRecordDetailDto>(
                new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        if (!_currentUser.HasPermission(SystemPermissions.AttendanceRegisterTemporary))
        {
            return Result.Failure<AttendanceRecordDetailDto>(
                new Error("attendance.forbidden", "مجوز ثبت تردد موقت اضطراری را ندارید.", ErrorType.Forbidden));
        }

        var targetEmployee = await _db.Employees
            .FirstOrDefaultAsync(e => e.Id == request.EmployeeId, ct);

        if (targetEmployee is null)
        {
            return Result.Failure<AttendanceRecordDetailDto>(
                new Error("employee.not_found", "کارمند مورد نظر یافت نشد.", ErrorType.NotFound));
        }

        if (targetEmployee.Status != EmploymentStatus.Active || targetEmployee.IsArchived)
        {
            return Result.Failure<AttendanceRecordDetailDto>(
                new Error("employee.inactive", "امکان ثبت تردد موقت برای کارمند غیرفعال یا قطع همکاری‌شده وجود ندارد.", ErrorType.Conflict));
        }

        // Supervisors can ONLY register temporary attendance for employees in their authorized unit/workgroup.
        var isGeneralManager = _currentUser.HasRole(SystemRoles.GeneralManager);
        if (!isGeneralManager)
        {
            var scope = await ResolveSupervisorScopeAsync(_currentUser.UserId.Value, ct);
            var inUnit =
                (targetEmployee.DepartmentId.HasValue && scope.DepartmentIds.Contains(targetEmployee.DepartmentId.Value)) ||
                (targetEmployee.WorkGroupId.HasValue && scope.WorkGroupIds.Contains(targetEmployee.WorkGroupId.Value));

            if (!inUnit)
            {
                await _audit.WriteAsync(new AuditEntryInput(
                    ActionType: "ATTENDANCE_TEMPORARY_FORBIDDEN_UNIT",
                    EntityName: nameof(AttendanceRecord),
                    RecordId: targetEmployee.Id.ToString(),
                    NewValues: new
                    {
                        SupervisorUserId = _currentUser.UserId.Value,
                        TargetEmployeeId = targetEmployee.Id,
                        targetEmployee.DepartmentId,
                        targetEmployee.WorkGroupId
                    },
                    Reason: "تلاش سرپرست برای ثبت تردد موقت خارج از واحد یا گروه کاری مجاز مسدود شد.",
                    IsSecurityEvent: true,
                    StatusCode: 403), ct);

                return Result.Failure<AttendanceRecordDetailDto>(
                    new Error(
                        "attendance.supervisor_out_of_unit",
                        "سرپرست فقط مجاز به ثبت تردد موقت برای کارکنان واحد یا گروه کاری مجاز خود است.",
                        ErrorType.Forbidden));
            }
        }

        var network = _currentUser.NetworkEvaluation;
        var proposedCheckInUtc = request.ProposedCheckInUtc.ToUniversalTime();
        var proposedCheckOutUtc = request.ProposedCheckOutUtc?.ToUniversalTime();
        var reason = request.Reason.Trim();
        var baseIdempotency = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? $"temp-{Guid.CreateVersion7():N}"
            : request.IdempotencyKey.Trim();

        AuditEntryInput? auditToWrite = null;

        var txResult = await _db.ExecuteInTransactionAsync(async innerCt =>
        {
            var now = _clock.UtcNow;

            var existingEvent = await _db.AttendanceEvents
                .FirstOrDefaultAsync(e =>
                    e.EmployeeId == targetEmployee.Id &&
                    e.IdempotencyKey == baseIdempotency,
                    innerCt);

            if (existingEvent is not null)
            {
                return Result.Success(existingEvent.AttendanceRecordId);
            }

            var record = new AttendanceRecord
            {
                EmployeeId = targetEmployee.Id,
                AttendanceDateIran = IranTimeZoneHelper.GetIranDate(proposedCheckInUtc),
                CheckInUtc = proposedCheckInUtc,
                CheckOutUtc = proposedCheckOutUtc,
                Status = AttendanceRecordStatus.PendingManagerApproval,
                SourceType = AttendanceSourceType.SupervisorTemporary,
                SyncStatus = AttendanceSyncStatus.SyncedRealtime,
                IsTemporary = true,
                RegisteredBySupervisorUserId = _currentUser.UserId.Value,
                TemporaryRegistrationReason = reason,
                TemporaryRegisteredAtUtc = now,
                RequiresManagerApproval = true,
                ShiftLinkStatus = ShiftLinkStatus.Unassigned,
                ShiftEvaluationNote = DefaultUnassignedShiftNote,
                CreatedAtUtc = now
            };

            _db.AttendanceRecords.Add(record);

            var checkInEvent = CreateAttendanceEvent(
                record,
                targetEmployee.Id,
                device: null,
                AttendanceEventType.CheckIn,
                AttendanceSourceType.SupervisorTemporary,
                clientEventId: $"{baseIdempotency}-in",
                idempotencyKey: baseIdempotency,
                serverRecordedAtUtc: now,
                deviceClaimedAtUtc: proposedCheckInUtc,
                network,
                AttendanceVerificationMethod.AppSessionOnly,
                AttendanceVerificationOutcome.BypassedBySupervisor,
                AttendanceSyncStatus.SyncedRealtime,
                notes: $"ثبت موقت توسط سرپرست ({_currentUser.Username}): {reason}");

            _db.AttendanceEvents.Add(checkInEvent);

            if (proposedCheckOutUtc.HasValue)
            {
                var checkOutEvent = CreateAttendanceEvent(
                    record,
                    targetEmployee.Id,
                    device: null,
                    AttendanceEventType.CheckOut,
                    AttendanceSourceType.SupervisorTemporary,
                    clientEventId: $"{baseIdempotency}-out",
                    idempotencyKey: $"{baseIdempotency}-out",
                    serverRecordedAtUtc: now,
                    deviceClaimedAtUtc: proposedCheckOutUtc.Value,
                    network,
                    AttendanceVerificationMethod.AppSessionOnly,
                    AttendanceVerificationOutcome.BypassedBySupervisor,
                    AttendanceSyncStatus.SyncedRealtime,
                    notes: $"ثبت موقت خروج توسط سرپرست ({_currentUser.Username}): {reason}");

                _db.AttendanceEvents.Add(checkOutEvent);
            }

            await _db.SaveChangesAsync(innerCt);

            auditToWrite = new AuditEntryInput(
                ActionType: "ATTENDANCE_TEMPORARY_REGISTERED",
                EntityName: nameof(AttendanceRecord),
                RecordId: record.Id.ToString(),
                NewValues: new
                {
                    record.Id,
                    EmployeeId = targetEmployee.Id,
                    targetEmployee.PersonnelCode,
                    record.AttendanceDateIran,
                    record.CheckInUtc,
                    record.CheckOutUtc,
                    Status = record.Status.ToString(),
                    record.IsTemporary,
                    record.RequiresManagerApproval,
                    RegisteredBySupervisorUserId = _currentUser.UserId.Value,
                    RegisteredBySupervisorUsername = _currentUser.Username,
                    TemporaryRegisteredAtUtc = now,
                    NetworkZone = network.Zone.ToString(),
                    ClientIp = network.ResolvedClientIp?.ToString(),
                    RequestId = _currentUser.RequestId
                },
                Reason: reason,
                IsSecurityEvent: true,
                StatusCode: 201);

            return Result.Success(record.Id);
        }, ct);

        if (txResult.IsFailure)
        {
            return Result.Failure<AttendanceRecordDetailDto>(txResult.Error);
        }

        if (auditToWrite is not null)
        {
            await _audit.WriteAsync(auditToWrite, ct);
        }

        var reloaded = await QueryRecordDetails().FirstAsync(r => r.Id == txResult.Value, ct);
        return Result.Success(MapDetail(reloaded));
    }

    public async Task<Result<AttendanceRecordDetailDto>> ReviewTemporaryAttendanceAsync(
        Guid recordId,
        AttendanceDecisionRequest request,
        CancellationToken ct = default)
    {
        var managerGate = await EnforceGeneralManagerApprovalGateAsync("ATTENDANCE_TEMPORARY_REVIEW", recordId.ToString(), ct);
        if (managerGate.IsFailure)
        {
            return Result.Failure<AttendanceRecordDetailDto>(managerGate.Error);
        }

        var network = _currentUser.NetworkEvaluation;
        var comment = request.Comment.Trim();
        AuditEntryInput? auditToWrite = null;

        var txResult = await _db.ExecuteInTransactionAsync(async innerCt =>
        {
            var record = await _db.AttendanceRecords
                .Include(r => r.Employee)
                .FirstOrDefaultAsync(r => r.Id == recordId, innerCt);

            if (record is null)
            {
                return Result.Failure<Guid>(
                    new Error("attendance.not_found", "رکورد حضور و غیاب یافت نشد.", ErrorType.NotFound));
            }

            if (!record.IsTemporary || record.Status != AttendanceRecordStatus.PendingManagerApproval)
            {
                return Result.Failure<Guid>(
                    new Error("attendance.temporary_not_pending", "این رکورد در وضعیت تردد موقت منتظر تأیید مدیر کل قرار ندارد.", ErrorType.Conflict));
            }

            var now = _clock.UtcNow;
            var previousState = new
            {
                record.CheckInUtc,
                record.CheckOutUtc,
                Status = record.Status.ToString(),
                record.RequiresManagerApproval
            };

            record.RequiresManagerApproval = false;
            record.ApprovedByManagerUserId = _currentUser.UserId!.Value;
            record.ManagerDecisionAtUtc = now;
            record.ManagerDecisionNotes = comment;
            record.Status = request.Approve
                ? (record.CheckOutUtc.HasValue ? AttendanceRecordStatus.Completed : AttendanceRecordStatus.Open)
                : AttendanceRecordStatus.Rejected;
            record.UpdatedAtUtc = now;

            var newState = new
            {
                record.CheckInUtc,
                record.CheckOutUtc,
                Status = record.Status.ToString(),
                record.RequiresManagerApproval
            };

            var review = new AttendanceReview
            {
                AttendanceRecordId = record.Id,
                ReviewType = AttendanceReviewType.TemporaryEntryApproval,
                Decision = request.Approve ? AttendanceReviewDecision.Approved : AttendanceReviewDecision.Rejected,
                ReviewerUserId = _currentUser.UserId.Value,
                ReviewerUsername = _currentUser.Username ?? "general_manager",
                ReviewerRoleSnapshot = string.Join(",", _currentUser.Roles),
                Notes = comment,
                PreviousStateJson = JsonSerializer.Serialize(previousState),
                NewStateJson = JsonSerializer.Serialize(newState),
                ReviewedAtUtc = now,
                NetworkZone = network.Zone,
                ResolvedClientIp = network.ResolvedClientIp?.ToString(),
                RequestId = _currentUser.RequestId,
                CreatedAtUtc = now
            };

            _db.AttendanceReviews.Add(review);
            await _db.SaveChangesAsync(innerCt);

            auditToWrite = new AuditEntryInput(
                ActionType: request.Approve ? "ATTENDANCE_TEMPORARY_APPROVED" : "ATTENDANCE_TEMPORARY_REJECTED",
                EntityName: nameof(AttendanceRecord),
                RecordId: record.Id.ToString(),
                OldValues: previousState,
                NewValues: new
                {
                    record.Id,
                    ReviewId = review.Id,
                    EmployeeId = record.EmployeeId,
                    record.Employee.PersonnelCode,
                    newState.Status,
                    ReviewedByManagerUserId = _currentUser.UserId.Value,
                    ReviewedByManagerUsername = _currentUser.Username,
                    ReviewedAtUtc = now,
                    NetworkZone = network.Zone.ToString(),
                    ClientIp = network.ResolvedClientIp?.ToString(),
                    RequestId = _currentUser.RequestId
                },
                Reason: comment,
                IsSecurityEvent: true,
                StatusCode: 200);

            return Result.Success(record.Id);
        }, ct);

        if (txResult.IsFailure)
        {
            return Result.Failure<AttendanceRecordDetailDto>(txResult.Error);
        }

        if (auditToWrite is not null)
        {
            await _audit.WriteAsync(auditToWrite, ct);
        }

        var reloaded = await QueryRecordDetails().FirstAsync(r => r.Id == txResult.Value, ct);
        return Result.Success(MapDetail(reloaded));
    }

    public async Task<Result<IReadOnlyList<AttendanceDeviceDto>>> GetDevicesAsync(CancellationToken ct = default)
    {
        var devices = await _db.AttendanceDevices
            .AsNoTracking()
            .OrderByDescending(d => d.CreatedAtUtc)
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<AttendanceDeviceDto>>(devices.Select(MapDeviceDto).ToList());
    }

    public async Task<Result<AttendanceDeviceDto>> RegisterDeviceAsync(
        RegisterAttendanceDeviceRequest request,
        CancellationToken ct = default)
    {
        var code = request.DeviceCode.Trim().ToUpperInvariant();
        if (await _db.AttendanceDevices.AnyAsync(d => d.DeviceCode == code, ct))
        {
            return Result.Failure<AttendanceDeviceDto>(
                new Error("attendance.device_code_exists", $"دستگاه حضور و غیاب با کد '{code}' قبلاً ثبت شده است.", ErrorType.Conflict));
        }

        if (request.LinkedUserDeviceId.HasValue &&
            !await _db.Devices.AnyAsync(d => d.Id == request.LinkedUserDeviceId.Value, ct))
        {
            return Result.Failure<AttendanceDeviceDto>(
                new Error("device.not_found", "دستگاه کاربری ارجاع‌شده یافت نشد.", ErrorType.NotFound));
        }

        var now = _clock.UtcNow;
        var device = new AttendanceDevice
        {
            LinkedUserDeviceId = request.LinkedUserDeviceId,
            DeviceCode = code,
            Name = request.Name.Trim(),
            Kind = request.Kind,
            Platform = request.Platform,
            LocationLabel = request.LocationLabel?.Trim(),
            SupportsFaceRecognition = request.SupportsFaceRecognition,
            SupportsLivenessCheck = request.SupportsLivenessCheck,
            SupportsFingerprint = request.SupportsFingerprint,
            BiometricProviderName = string.IsNullOrWhiteSpace(request.BiometricProviderName) ? null : request.BiometricProviderName.Trim(),
            IsAuthorized = true,
            IsRevoked = false,
            CreatedAtUtc = now
        };

        _db.AttendanceDevices.Add(device);
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "ATTENDANCE_DEVICE_REGISTERED",
            EntityName: nameof(AttendanceDevice),
            RecordId: device.Id.ToString(),
            NewValues: new
            {
                device.Id,
                device.DeviceCode,
                device.Name,
                Kind = device.Kind.ToString(),
                device.SupportsFaceRecognition,
                device.SupportsLivenessCheck,
                device.SupportsFingerprint,
                device.BiometricProviderName
            },
            IsSecurityEvent: true,
            StatusCode: 201), ct);

        return Result.Success(MapDeviceDto(device));
    }

    public async Task<Result<AttendanceDeviceDto>> RevokeDeviceAsync(
        Guid deviceId,
        RevokeAttendanceDeviceRequest request,
        CancellationToken ct = default)
    {
        var device = await _db.AttendanceDevices.FirstOrDefaultAsync(d => d.Id == deviceId, ct);
        if (device is null)
        {
            return Result.Failure<AttendanceDeviceDto>(
                new Error("attendance.device_not_found", "دستگاه حضور و غیاب یافت نشد.", ErrorType.NotFound));
        }

        if (device.IsRevoked)
        {
            return Result.Failure<AttendanceDeviceDto>(
                new Error("attendance.device_already_revoked", "این دستگاه قبلاً ابطال شده است.", ErrorType.Conflict));
        }

        var now = _clock.UtcNow;
        device.IsAuthorized = false;
        device.IsRevoked = true;
        device.RevokedAtUtc = now;
        device.RevocationReason = request.Reason.Trim();
        device.UpdatedAtUtc = now;

        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "ATTENDANCE_DEVICE_REVOKED",
            EntityName: nameof(AttendanceDevice),
            RecordId: device.Id.ToString(),
            OldValues: new { IsAuthorized = true, IsRevoked = false },
            NewValues: new { IsAuthorized = false, IsRevoked = true, device.RevokedAtUtc },
            Reason: device.RevocationReason,
            IsSecurityEvent: true,
            StatusCode: 200), ct);

        return Result.Success(MapDeviceDto(device));
    }

    private async Task DetectAndFlagOverdueOpenRecordsAsync(CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var todayIran = IranTimeZoneHelper.GetIranDate(now);
        var thresholdCutoff = now.AddHours(-_options.IncompleteThresholdHours);

        var overdueRecords = await _db.AttendanceRecords
            .Include(r => r.Employee)
            .Where(r =>
                r.Status == AttendanceRecordStatus.Open &&
                r.CheckOutUtc == null &&
                (r.AttendanceDateIran < todayIran || (r.CheckInUtc.HasValue && r.CheckInUtc.Value <= thresholdCutoff)))
            .ToListAsync(ct);

        if (overdueRecords.Count == 0)
        {
            return;
        }

        foreach (var record in overdueRecords)
        {
            FlagRecordAsIncomplete(record, now);
        }

        await _db.SaveChangesAsync(ct);

        foreach (var record in overdueRecords)
        {
            await _audit.WriteAsync(BuildIncompleteFlagAudit(record.Employee, record, now), ct);
        }
    }

    private async Task<Result<PagedResult<AttendanceRecordSummaryDto>>> QueryRecordsInternalAsync(
        PaginationQuery pagination,
        Guid? forcedEmployeeId,
        Guid? filterEmployeeId,
        Guid? departmentId,
        DateOnly? fromDate,
        DateOnly? toDate,
        AttendanceRecordStatus? status,
        bool onlyIncomplete,
        CancellationToken ct)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<PagedResult<AttendanceRecordSummaryDto>>(
                new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var query = _db.AttendanceRecords
            .AsNoTracking()
            .Include(r => r.Employee)
                .ThenInclude(e => e.Department)
            .Include(r => r.Employee)
                .ThenInclude(e => e.WorkGroup)
            .AsQueryable();

        if (forcedEmployeeId.HasValue)
        {
            query = query.Where(r => r.EmployeeId == forcedEmployeeId.Value);
        }
        else if (_currentUser.HasPermission(SystemPermissions.AttendanceReadReports))
        {
            if (filterEmployeeId.HasValue)
            {
                query = query.Where(r => r.EmployeeId == filterEmployeeId.Value);
            }
        }
        else if (_currentUser.HasPermission(SystemPermissions.AttendanceReadUnit))
        {
            var scope = await ResolveSupervisorScopeAsync(_currentUser.UserId.Value, ct);

            if (filterEmployeeId.HasValue)
            {
                var target = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == filterEmployeeId.Value, ct);
                if (target is null)
                {
                    return Result.Failure<PagedResult<AttendanceRecordSummaryDto>>(
                        new Error("employee.not_found", "کارمند مورد نظر یافت نشد.", ErrorType.NotFound));
                }

                var allowed =
                    target.UserId == _currentUser.UserId.Value ||
                    (target.DepartmentId.HasValue && scope.DepartmentIds.Contains(target.DepartmentId.Value)) ||
                    (target.WorkGroupId.HasValue && scope.WorkGroupIds.Contains(target.WorkGroupId.Value));

                if (!allowed)
                {
                    return Result.Failure<PagedResult<AttendanceRecordSummaryDto>>(
                        new Error("attendance.forbidden_unit", "سرپرست فقط مجاز به مشاهده تردد کارکنان واحد یا گروه کاری خود است.", ErrorType.Forbidden));
                }

                query = query.Where(r => r.EmployeeId == filterEmployeeId.Value);
            }
            else
            {
                query = query.Where(r =>
                    r.Employee.UserId == _currentUser.UserId.Value ||
                    (r.Employee.DepartmentId.HasValue && scope.DepartmentIds.Contains(r.Employee.DepartmentId.Value)) ||
                    (r.Employee.WorkGroupId.HasValue && scope.WorkGroupIds.Contains(r.Employee.WorkGroupId.Value)));
            }
        }
        else if (_currentUser.HasPermission(SystemPermissions.AttendanceReadSelf))
        {
            var ownEmployee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.UserId == _currentUser.UserId.Value, ct);
            if (ownEmployee is null)
            {
                return Result.Failure<PagedResult<AttendanceRecordSummaryDto>>(
                    new Error("employee.not_found", "پرونده پرسنلی برای حساب شما یافت نشد.", ErrorType.NotFound));
            }

            if (filterEmployeeId.HasValue && filterEmployeeId.Value != ownEmployee.Id)
            {
                return Result.Failure<PagedResult<AttendanceRecordSummaryDto>>(
                    new Error("attendance.forbidden_self_only", "دسترسی به ترددهای سایر کارکنان مجاز نیست.", ErrorType.Forbidden));
            }

            query = query.Where(r => r.EmployeeId == ownEmployee.Id);
        }
        else
        {
            return Result.Failure<PagedResult<AttendanceRecordSummaryDto>>(
                new Error("attendance.forbidden", "مجوز مشاهده اطلاعات حضور و غیاب را ندارید.", ErrorType.Forbidden));
        }

        if (departmentId.HasValue)
        {
            query = query.Where(r => r.Employee.DepartmentId == departmentId.Value);
        }

        if (fromDate.HasValue)
        {
            query = query.Where(r => r.AttendanceDateIran >= fromDate.Value);
        }

        if (toDate.HasValue)
        {
            query = query.Where(r => r.AttendanceDateIran <= toDate.Value);
        }

        if (onlyIncomplete)
        {
            query = query.Where(r => r.Status == AttendanceRecordStatus.Incomplete || r.IsIncompleteFlagged);
        }
        else if (status.HasValue)
        {
            query = query.Where(r => r.Status == status.Value);
        }

        var totalCount = await query.CountAsync(ct);

        var ordered = pagination.SortDescending
            ? query.OrderByDescending(r => r.AttendanceDateIran).ThenByDescending(r => r.CreatedAtUtc)
            : query.OrderBy(r => r.AttendanceDateIran).ThenBy(r => r.CreatedAtUtc);

        var rows = await ordered
            .Skip((pagination.NormalizedPage - 1) * pagination.NormalizedPageSize)
            .Take(pagination.NormalizedPageSize)
            .ToListAsync(ct);

        var items = rows.Select(MapSummary).ToList();
        return Result.Success(new PagedResult<AttendanceRecordSummaryDto>(
            items,
            pagination.NormalizedPage,
            pagination.NormalizedPageSize,
            totalCount));
    }

    private async Task<Result<Employee>> ResolveAuthenticatedActiveEmployeeAsync(CancellationToken ct)
    {
        var employeeResult = await ResolveAuthenticatedEmployeeAnyStatusAsync(ct);
        if (employeeResult.IsFailure)
        {
            return employeeResult;
        }

        var employee = employeeResult.Value!;
        if (employee.Status != EmploymentStatus.Active || employee.IsArchived)
        {
            return Result.Failure<Employee>(
                new Error("employee.inactive", "امکان ثبت تردد برای حساب غیرفعال یا قطع همکاری‌شده وجود ندارد.", ErrorType.Forbidden));
        }

        return Result.Success(employee);
    }

    private async Task<Result<Employee>> ResolveAuthenticatedEmployeeAnyStatusAsync(CancellationToken ct)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<Employee>(
                new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var employee = await _db.Employees
            .FirstOrDefaultAsync(e => e.UserId == _currentUser.UserId.Value, ct);

        if (employee is null)
        {
            return Result.Failure<Employee>(
                new Error("employee.not_found", "حساب کاربری شما به هیچ پرونده پرسنلی متصل نیست.", ErrorType.NotFound));
        }

        return Result.Success(employee);
    }

    private async Task<Result<AttendanceDevice?>> ResolveAuthorizedDeviceAsync(
        string? deviceCode,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(deviceCode))
        {
            return Result.Success<AttendanceDevice?>(null);
        }

        var normalized = deviceCode.Trim().ToUpperInvariant();
        var device = await _db.AttendanceDevices
            .FirstOrDefaultAsync(d => d.DeviceCode == normalized, ct);

        if (device is null)
        {
            return Result.Failure<AttendanceDevice?>(
                new Error("attendance.device_not_found", $"دستگاه با کد '{normalized}' در سامانه ثبت نشده است.", ErrorType.NotFound));
        }

        if (!device.IsAuthorized || device.IsRevoked)
        {
            return Result.Failure<AttendanceDevice?>(
                new Error("attendance.device_revoked", "این دستگاه غیرمجاز یا ابطال شده است.", ErrorType.Forbidden));
        }

        device.LastSeenAtUtc = now;
        return Result.Success<AttendanceDevice?>(device);
    }

    private async Task<Result> EnforceGeneralManagerApprovalGateAsync(
        string actionContext,
        string recordId,
        CancellationToken ct)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure(new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        if (!_currentUser.HasRole(SystemRoles.GeneralManager) || !_currentUser.HasPermission(SystemPermissions.AttendanceApprove))
        {
            return Result.Failure(
                new Error("attendance.gm_only", "تأیید یا رد اصلاحات، ترددهای موقت و ترددهای ناقص فقط توسط مدیر کل مجاز است.", ErrorType.Forbidden));
        }

        var network = _currentUser.NetworkEvaluation;
        if (!network.IsAllowedForManagerRemoteAccess)
        {
            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "ATTENDANCE_MANAGER_NETWORK_DENIED",
                EntityName: nameof(AttendanceRecord),
                RecordId: recordId,
                NewValues: new
                {
                    ActionContext = actionContext,
                    ManagerUserId = _currentUser.UserId.Value,
                    NetworkZone = network.Zone.ToString(),
                    ClientIp = network.ResolvedClientIp?.ToString(),
                    network.ReasonCode,
                    RequestId = _currentUser.RequestId
                },
                Reason: "عملیات تأیید مدیر از خارج از شبکه داخلی کارخانه یا VPN مجاز مدیران مسدود شد.",
                IsSecurityEvent: true,
                StatusCode: 403), ct);

            return Result.Failure(
                new Error(
                    "attendance.manager_network_forbidden",
                    "دسترسی مدیریتی از راه دور فقط از طریق شبکه کارخانه یا VPN مجاز مدیران امکان‌پذیر است.",
                    ErrorType.Forbidden));
        }

        return Result.Success();
    }

    private async Task<bool> CanCurrentUserAccessEmployeeRecordAsync(Employee employee, CancellationToken ct)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return false;
        }

        if (employee.UserId == _currentUser.UserId.Value)
        {
            return true;
        }

        if (_currentUser.HasPermission(SystemPermissions.AttendanceReadReports))
        {
            return true;
        }

        if (_currentUser.HasPermission(SystemPermissions.AttendanceReadUnit))
        {
            var scope = await ResolveSupervisorScopeAsync(_currentUser.UserId.Value, ct);
            return
                (employee.DepartmentId.HasValue && scope.DepartmentIds.Contains(employee.DepartmentId.Value)) ||
                (employee.WorkGroupId.HasValue && scope.WorkGroupIds.Contains(employee.WorkGroupId.Value));
        }

        return false;
    }

    private async Task<(HashSet<Guid> DepartmentIds, HashSet<Guid> WorkGroupIds)> ResolveSupervisorScopeAsync(
        Guid userId,
        CancellationToken ct)
    {
        var supervisorEmployee = await _db.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.UserId == userId, ct);

        var departmentIds = new HashSet<Guid>();
        var workGroupIds = new HashSet<Guid>();

        if (supervisorEmployee is null)
        {
            return (departmentIds, workGroupIds);
        }

        if (supervisorEmployee.DepartmentId.HasValue)
        {
            departmentIds.Add(supervisorEmployee.DepartmentId.Value);
        }

        if (supervisorEmployee.WorkGroupId.HasValue)
        {
            workGroupIds.Add(supervisorEmployee.WorkGroupId.Value);
        }

        var supervisedDepts = await _db.Departments
            .AsNoTracking()
            .Where(d => d.SupervisorEmployeeId == supervisorEmployee.Id)
            .Select(d => d.Id)
            .ToListAsync(ct);

        foreach (var id in supervisedDepts)
        {
            departmentIds.Add(id);
        }

        var supervisedGroups = await _db.WorkGroups
            .AsNoTracking()
            .Where(g => g.SupervisorEmployeeId == supervisorEmployee.Id)
            .Select(g => g.Id)
            .ToListAsync(ct);

        foreach (var id in supervisedGroups)
        {
            workGroupIds.Add(id);
        }

        return (departmentIds, workGroupIds);
    }

    private static Result<AttendanceVerificationOutcome> EvaluateVerificationMethod(AttendanceVerificationMethod method)
    {
        if (method == AttendanceVerificationMethod.AppSessionOnly)
        {
            return Result.Success(AttendanceVerificationOutcome.Verified);
        }

        // Biometric verification methods require a real external/hardware biometric engine.
        // We NEVER fake/mock face recognition, liveness, or fingerprint verification.
        return Result.Failure<AttendanceVerificationOutcome>(
            new Error(
                "attendance.biometric_provider_not_configured",
                "سرویس واقعی احراز هویت بیومتریک (تشخیص چهره/Liveness/اثر انگشت) هنوز به سامانه متصل نشده است.",
                ErrorType.Unavailable));
    }

    private bool IsRecordOverdueForIncomplete(AttendanceRecord record, DateTimeOffset now, DateOnly todayIran)
    {
        if (record.AttendanceDateIran < todayIran)
        {
            return true;
        }

        return record.CheckInUtc.HasValue &&
               (now - record.CheckInUtc.Value) >= TimeSpan.FromHours(_options.IncompleteThresholdHours);
    }

    private static void FlagRecordAsIncomplete(AttendanceRecord record, DateTimeOffset now)
    {
        record.Status = AttendanceRecordStatus.Incomplete;
        record.IsIncompleteFlagged = true;
        record.IncompleteFlaggedAtUtc ??= now;
        record.IncompleteManagerNotifiedAtUtc ??= now;
        record.UpdatedAtUtc = now;
    }

    private AuditEntryInput BuildIncompleteFlagAudit(Employee employee, AttendanceRecord record, DateTimeOffset now)
    {
        return new AuditEntryInput(
            ActionType: "ATTENDANCE_INCOMPLETE_FLAGGED",
            EntityName: nameof(AttendanceRecord),
            RecordId: record.Id.ToString(),
            OldValues: new { Status = AttendanceRecordStatus.Open.ToString() },
            NewValues: new
            {
                record.Id,
                EmployeeId = employee.Id,
                employee.PersonnelCode,
                record.AttendanceDateIran,
                record.CheckInUtc,
                CheckOutUtc = (DateTimeOffset?)null,
                Status = record.Status.ToString(),
                record.IsIncompleteFlagged,
                FlaggedAtUtc = now,
                RequestId = _currentUser.RequestId
            },
            Reason: "تردد دارای ورود بدون خروج شناسایی و بدون تکمیل خودکار یا حذف، به عنوان تردد ناقص برای بررسی مدیر کل ثبت شد.",
            IsSecurityEvent: false,
            StatusCode: 200);
    }

    private AttendanceEvent CreateAttendanceEvent(
        AttendanceRecord record,
        Guid employeeId,
        AttendanceDevice? device,
        AttendanceEventType eventType,
        AttendanceSourceType sourceType,
        string clientEventId,
        string idempotencyKey,
        DateTimeOffset serverRecordedAtUtc,
        DateTimeOffset? deviceClaimedAtUtc,
        NetworkAccessEvaluation network,
        AttendanceVerificationMethod verificationMethod,
        AttendanceVerificationOutcome verificationOutcome,
        AttendanceSyncStatus syncStatus,
        string? notes)
    {
        return new AttendanceEvent
        {
            AttendanceRecord = record,
            EmployeeId = employeeId,
            AttendanceDeviceId = device?.Id,
            EventType = eventType,
            SourceType = sourceType,
            ClientEventId = clientEventId,
            IdempotencyKey = idempotencyKey,
            ServerRecordedAtUtc = serverRecordedAtUtc,
            DeviceClaimedAtUtc = deviceClaimedAtUtc,
            NetworkZone = network.Zone,
            ResolvedClientIp = network.ResolvedClientIp?.ToString(),
            IsViaTrustedProxy = network.IsViaTrustedProxy,
            NetworkPolicyReason = network.ReasonCode,
            VerificationMethod = verificationMethod,
            VerificationOutcome = verificationOutcome,
            VerificationProvider = device?.BiometricProviderName,
            SyncStatus = syncStatus,
            RequestId = _currentUser.RequestId,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            CreatedAtUtc = serverRecordedAtUtc
        };
    }

    private IQueryable<AttendanceRecord> QueryRecordDetails()
    {
        return _db.AttendanceRecords
            .AsNoTracking()
            .Include(r => r.Employee)
                .ThenInclude(e => e.Department)
            .Include(r => r.Employee)
                .ThenInclude(e => e.WorkGroup)
            .Include(r => r.RegisteredBySupervisorUser)
            .Include(r => r.ApprovedByManagerUser)
            .Include(r => r.Events)
                .ThenInclude(ev => ev.AttendanceDevice)
            .Include(r => r.CorrectionRequests)
            .Include(r => r.Reviews);
    }

    private AttendancePunchResponse BuildPunchResponse(
        Employee employee,
        AttendanceRecord record,
        AttendanceEvent punchEvent,
        bool isDuplicateReplay)
    {
        return new AttendancePunchResponse(
            AttendanceRecordId: record.Id,
            AttendanceEventId: punchEvent.Id,
            EmployeeId: employee.Id,
            PersonnelCode: employee.PersonnelCode,
            AttendanceDateIran: record.AttendanceDateIran,
            EventType: punchEvent.EventType,
            RecordStatus: record.Status,
            ServerRecordedAtUtc: punchEvent.ServerRecordedAtUtc,
            ServerRecordedAtIran: IranTimeZoneHelper.FormatIranDisplay(punchEvent.ServerRecordedAtUtc)!,
            NetworkZone: punchEvent.NetworkZone,
            ResolvedClientIp: punchEvent.ResolvedClientIp,
            VerificationMethod: punchEvent.VerificationMethod,
            VerificationOutcome: punchEvent.VerificationOutcome,
            SyncStatus: punchEvent.SyncStatus,
            ShiftLinkStatus: record.ShiftLinkStatus,
            ShiftEvaluationNote: record.ShiftEvaluationNote,
            IsDuplicateReplay: isDuplicateReplay,
            RequestId: punchEvent.RequestId);
    }

    private static AttendanceRecordSummaryDto MapSummary(AttendanceRecord r) => new(
        Id: r.Id,
        EmployeeId: r.EmployeeId,
        PersonnelCode: r.Employee.PersonnelCode,
        EmployeeFullName: $"{r.Employee.FirstName} {r.Employee.LastName}".Trim(),
        DepartmentId: r.Employee.DepartmentId,
        DepartmentName: r.Employee.Department?.Name,
        WorkGroupId: r.Employee.WorkGroupId,
        WorkGroupName: r.Employee.WorkGroup?.Name,
        AttendanceDateIran: r.AttendanceDateIran,
        CheckInUtc: r.CheckInUtc,
        CheckInIran: IranTimeZoneHelper.FormatIranDisplay(r.CheckInUtc),
        CheckOutUtc: r.CheckOutUtc,
        CheckOutIran: IranTimeZoneHelper.FormatIranDisplay(r.CheckOutUtc),
        CheckInClaimedDeviceUtc: r.CheckInClaimedDeviceUtc,
        CheckOutClaimedDeviceUtc: r.CheckOutClaimedDeviceUtc,
        Status: r.Status,
        SourceType: r.SourceType,
        SyncStatus: r.SyncStatus,
        IsIncompleteFlagged: r.IsIncompleteFlagged,
        IsTemporary: r.IsTemporary,
        RequiresManagerApproval: r.RequiresManagerApproval,
        AssignedShiftId: r.AssignedShiftId,
        ShiftLinkStatus: r.ShiftLinkStatus,
        ShiftEvaluationNote: r.ShiftEvaluationNote,
        CreatedAtUtc: r.CreatedAtUtc);

    private static AttendanceRecordDetailDto MapDetail(AttendanceRecord r) => new(
        Id: r.Id,
        EmployeeId: r.EmployeeId,
        PersonnelCode: r.Employee.PersonnelCode,
        EmployeeFullName: $"{r.Employee.FirstName} {r.Employee.LastName}".Trim(),
        DepartmentId: r.Employee.DepartmentId,
        DepartmentName: r.Employee.Department?.Name,
        WorkGroupId: r.Employee.WorkGroupId,
        WorkGroupName: r.Employee.WorkGroup?.Name,
        AttendanceDateIran: r.AttendanceDateIran,
        CheckInUtc: r.CheckInUtc,
        CheckInIran: IranTimeZoneHelper.FormatIranDisplay(r.CheckInUtc),
        CheckOutUtc: r.CheckOutUtc,
        CheckOutIran: IranTimeZoneHelper.FormatIranDisplay(r.CheckOutUtc),
        CheckInClaimedDeviceUtc: r.CheckInClaimedDeviceUtc,
        CheckInClaimedDeviceIran: IranTimeZoneHelper.FormatIranDisplay(r.CheckInClaimedDeviceUtc),
        CheckOutClaimedDeviceUtc: r.CheckOutClaimedDeviceUtc,
        CheckOutClaimedDeviceIran: IranTimeZoneHelper.FormatIranDisplay(r.CheckOutClaimedDeviceUtc),
        Status: r.Status,
        SourceType: r.SourceType,
        SyncStatus: r.SyncStatus,
        IsIncompleteFlagged: r.IsIncompleteFlagged,
        IncompleteFlaggedAtUtc: r.IncompleteFlaggedAtUtc,
        IncompleteManagerNotifiedAtUtc: r.IncompleteManagerNotifiedAtUtc,
        IsTemporary: r.IsTemporary,
        RegisteredBySupervisorUserId: r.RegisteredBySupervisorUserId,
        RegisteredBySupervisorUsername: r.RegisteredBySupervisorUser?.Username,
        TemporaryRegistrationReason: r.TemporaryRegistrationReason,
        TemporaryRegisteredAtUtc: r.TemporaryRegisteredAtUtc,
        RequiresManagerApproval: r.RequiresManagerApproval,
        ApprovedByManagerUserId: r.ApprovedByManagerUserId,
        ApprovedByManagerUsername: r.ApprovedByManagerUser?.Username,
        ManagerDecisionAtUtc: r.ManagerDecisionAtUtc,
        ManagerDecisionNotes: r.ManagerDecisionNotes,
        AssignedShiftId: r.AssignedShiftId,
        ShiftLinkStatus: r.ShiftLinkStatus,
        ShiftEvaluationNote: r.ShiftEvaluationNote,
        Events: r.Events
            .OrderBy(e => e.ServerRecordedAtUtc)
            .Select(e => new AttendanceEventDto(
                e.Id,
                e.EventType,
                e.SourceType,
                e.ClientEventId,
                e.IdempotencyKey,
                e.ServerRecordedAtUtc,
                IranTimeZoneHelper.FormatIranDisplay(e.ServerRecordedAtUtc)!,
                e.DeviceClaimedAtUtc,
                IranTimeZoneHelper.FormatIranDisplay(e.DeviceClaimedAtUtc),
                e.AttendanceDeviceId,
                e.AttendanceDevice?.DeviceCode,
                e.NetworkZone,
                e.ResolvedClientIp,
                e.IsViaTrustedProxy,
                e.NetworkPolicyReason,
                e.VerificationMethod,
                e.VerificationOutcome,
                e.VerificationProvider,
                e.VerificationConfidenceScore,
                e.VerificationReferenceId,
                e.SyncStatus,
                e.RequestId,
                e.Notes))
            .ToList(),
        CorrectionRequests: r.CorrectionRequests
            .OrderByDescending(c => c.RequestedAtUtc)
            .Select(c =>
            {
                c.Employee ??= r.Employee;
                c.AttendanceRecord ??= r;
                return MapCorrectionDto(c);
            })
            .ToList(),
        Reviews: r.Reviews
            .OrderByDescending(rv => rv.ReviewedAtUtc)
            .Select(rv => new AttendanceReviewDto(
                rv.Id,
                rv.AttendanceRecordId,
                rv.CorrectionRequestId,
                rv.ReviewType,
                rv.Decision,
                rv.ReviewerUserId,
                rv.ReviewerUsername,
                rv.ReviewerRoleSnapshot,
                rv.Notes,
                rv.PreviousStateJson,
                rv.NewStateJson,
                rv.ReviewedAtUtc,
                IranTimeZoneHelper.FormatIranDisplay(rv.ReviewedAtUtc)!,
                rv.NetworkZone,
                rv.ResolvedClientIp,
                rv.RequestId))
            .ToList(),
        CreatedAtUtc: r.CreatedAtUtc,
        UpdatedAtUtc: r.UpdatedAtUtc);

    private static AttendanceCorrectionRequestDto MapCorrectionDto(AttendanceCorrectionRequest c) => new(
        Id: c.Id,
        AttendanceRecordId: c.AttendanceRecordId,
        EmployeeId: c.EmployeeId,
        PersonnelCode: c.Employee.PersonnelCode,
        EmployeeFullName: $"{c.Employee.FirstName} {c.Employee.LastName}".Trim(),
        AttendanceDateIran: c.AttendanceRecord.AttendanceDateIran,
        OriginalCheckInUtc: c.OriginalCheckInUtc,
        OriginalCheckInIran: IranTimeZoneHelper.FormatIranDisplay(c.OriginalCheckInUtc),
        OriginalCheckOutUtc: c.OriginalCheckOutUtc,
        OriginalCheckOutIran: IranTimeZoneHelper.FormatIranDisplay(c.OriginalCheckOutUtc),
        ProposedCheckInUtc: c.ProposedCheckInUtc,
        ProposedCheckInIran: IranTimeZoneHelper.FormatIranDisplay(c.ProposedCheckInUtc),
        ProposedCheckOutUtc: c.ProposedCheckOutUtc,
        ProposedCheckOutIran: IranTimeZoneHelper.FormatIranDisplay(c.ProposedCheckOutUtc),
        Reason: c.Reason,
        Status: c.Status,
        RequestedAtUtc: c.RequestedAtUtc,
        RequestedAtIran: IranTimeZoneHelper.FormatIranDisplay(c.RequestedAtUtc)!,
        ReviewedByManagerUserId: c.ReviewedByManagerUserId,
        ReviewedByManagerUsername: c.ReviewedByManagerUsername,
        ReviewedAtUtc: c.ReviewedAtUtc,
        ReviewedAtIran: IranTimeZoneHelper.FormatIranDisplay(c.ReviewedAtUtc),
        ManagerComment: c.ManagerComment);

    private static AttendanceDeviceDto MapDeviceDto(AttendanceDevice d) => new(
        Id: d.Id,
        LinkedUserDeviceId: d.LinkedUserDeviceId,
        DeviceCode: d.DeviceCode,
        Name: d.Name,
        Kind: d.Kind,
        Platform: d.Platform,
        LocationLabel: d.LocationLabel,
        SupportsFaceRecognition: d.SupportsFaceRecognition,
        SupportsLivenessCheck: d.SupportsLivenessCheck,
        SupportsFingerprint: d.SupportsFingerprint,
        BiometricProviderName: d.BiometricProviderName,
        IsAuthorized: d.IsAuthorized,
        IsRevoked: d.IsRevoked,
        RevokedAtUtc: d.RevokedAtUtc,
        RevocationReason: d.RevocationReason,
        LastSeenAtUtc: d.LastSeenAtUtc,
        CreatedAtUtc: d.CreatedAtUtc);
}
