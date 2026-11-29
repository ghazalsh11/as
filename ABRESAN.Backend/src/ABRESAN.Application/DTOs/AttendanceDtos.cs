using ABRESAN.Domain.Enums;

namespace ABRESAN.Application.DTOs;

// Punch (Check-In / Check-Out)
public sealed record AttendancePunchRequest(
    string IdempotencyKey,
    string? ClientEventId = null,
    string? DeviceCode = null,
    AttendanceVerificationMethod VerificationMethod = AttendanceVerificationMethod.AppSessionOnly,
    string? Notes = null);

public sealed record AttendancePunchResponse(
    Guid AttendanceRecordId,
    Guid AttendanceEventId,
    Guid EmployeeId,
    string PersonnelCode,
    DateOnly AttendanceDateIran,
    AttendanceEventType EventType,
    AttendanceRecordStatus RecordStatus,
    DateTimeOffset ServerRecordedAtUtc,
    string ServerRecordedAtIran,
    NetworkZone NetworkZone,
    string? ResolvedClientIp,
    AttendanceVerificationMethod VerificationMethod,
    AttendanceVerificationOutcome VerificationOutcome,
    AttendanceSyncStatus SyncStatus,
    ShiftLinkStatus ShiftLinkStatus,
    string ShiftEvaluationNote,
    bool IsDuplicateReplay,
    string RequestId);

// Offline Batch Sync
public sealed record OfflineAttendanceEventItem(
    string ClientEventId,
    string IdempotencyKey,
    AttendanceEventType EventType,
    DateTimeOffset DeviceClaimedAtUtc,
    string? DeviceCode = null,
    AttendanceVerificationMethod VerificationMethod = AttendanceVerificationMethod.AppSessionOnly,
    string? Notes = null);

public sealed record OfflineAttendanceSyncRequest(
    IReadOnlyList<OfflineAttendanceEventItem> Events);

public sealed record OfflineAttendanceSyncItemResult(
    string ClientEventId,
    string IdempotencyKey,
    AttendanceEventType EventType,
    AttendanceSyncStatus SyncStatus,
    bool IsDuplicate,
    int AttemptCount,
    DateTimeOffset DeviceClaimedAtUtc,
    string DeviceClaimedAtIran,
    DateTimeOffset ServerReceivedAtUtc,
    string ServerReceivedAtIran,
    Guid? AttendanceRecordId,
    Guid? AttendanceEventId,
    string? RejectionReason);

public sealed record OfflineAttendanceSyncResponse(
    int TotalReceived,
    int SyncedCount,
    int DuplicateIgnoredCount,
    int RejectedCount,
    DateTimeOffset ServerProcessedAtUtc,
    string ServerProcessedAtIran,
    NetworkZone NetworkZone,
    string RequestId,
    IReadOnlyList<OfflineAttendanceSyncItemResult> Results);

// Attendance Record Views
public sealed record AttendanceRecordSummaryDto(
    Guid Id,
    Guid EmployeeId,
    string PersonnelCode,
    string EmployeeFullName,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? WorkGroupId,
    string? WorkGroupName,
    DateOnly AttendanceDateIran,
    DateTimeOffset? CheckInUtc,
    string? CheckInIran,
    DateTimeOffset? CheckOutUtc,
    string? CheckOutIran,
    DateTimeOffset? CheckInClaimedDeviceUtc,
    DateTimeOffset? CheckOutClaimedDeviceUtc,
    AttendanceRecordStatus Status,
    AttendanceSourceType SourceType,
    AttendanceSyncStatus SyncStatus,
    bool IsIncompleteFlagged,
    bool IsTemporary,
    bool RequiresManagerApproval,
    Guid? AssignedShiftId,
    ShiftLinkStatus ShiftLinkStatus,
    string ShiftEvaluationNote,
    DateTimeOffset CreatedAtUtc);

public sealed record AttendanceEventDto(
    Guid Id,
    AttendanceEventType EventType,
    AttendanceSourceType SourceType,
    string ClientEventId,
    string IdempotencyKey,
    DateTimeOffset ServerRecordedAtUtc,
    string ServerRecordedAtIran,
    DateTimeOffset? DeviceClaimedAtUtc,
    string? DeviceClaimedAtIran,
    Guid? AttendanceDeviceId,
    string? DeviceCode,
    NetworkZone NetworkZone,
    string? ResolvedClientIp,
    bool IsViaTrustedProxy,
    string NetworkPolicyReason,
    AttendanceVerificationMethod VerificationMethod,
    AttendanceVerificationOutcome VerificationOutcome,
    string? VerificationProvider,
    decimal? VerificationConfidenceScore,
    string? VerificationReferenceId,
    AttendanceSyncStatus SyncStatus,
    string RequestId,
    string? Notes);

public sealed record AttendanceCorrectionRequestDto(
    Guid Id,
    Guid AttendanceRecordId,
    Guid EmployeeId,
    string PersonnelCode,
    string EmployeeFullName,
    DateOnly AttendanceDateIran,
    DateTimeOffset? OriginalCheckInUtc,
    string? OriginalCheckInIran,
    DateTimeOffset? OriginalCheckOutUtc,
    string? OriginalCheckOutIran,
    DateTimeOffset? ProposedCheckInUtc,
    string? ProposedCheckInIran,
    DateTimeOffset? ProposedCheckOutUtc,
    string? ProposedCheckOutIran,
    string Reason,
    AttendanceCorrectionStatus Status,
    DateTimeOffset RequestedAtUtc,
    string RequestedAtIran,
    Guid? ReviewedByManagerUserId,
    string? ReviewedByManagerUsername,
    DateTimeOffset? ReviewedAtUtc,
    string? ReviewedAtIran,
    string? ManagerComment);

public sealed record AttendanceReviewDto(
    Guid Id,
    Guid AttendanceRecordId,
    Guid? CorrectionRequestId,
    AttendanceReviewType ReviewType,
    AttendanceReviewDecision Decision,
    Guid ReviewerUserId,
    string ReviewerUsername,
    string ReviewerRoleSnapshot,
    string Notes,
    string? PreviousStateJson,
    string? NewStateJson,
    DateTimeOffset ReviewedAtUtc,
    string ReviewedAtIran,
    NetworkZone NetworkZone,
    string? ResolvedClientIp,
    string RequestId);

public sealed record AttendanceRecordDetailDto(
    Guid Id,
    Guid EmployeeId,
    string PersonnelCode,
    string EmployeeFullName,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? WorkGroupId,
    string? WorkGroupName,
    DateOnly AttendanceDateIran,
    DateTimeOffset? CheckInUtc,
    string? CheckInIran,
    DateTimeOffset? CheckOutUtc,
    string? CheckOutIran,
    DateTimeOffset? CheckInClaimedDeviceUtc,
    string? CheckInClaimedDeviceIran,
    DateTimeOffset? CheckOutClaimedDeviceUtc,
    string? CheckOutClaimedDeviceIran,
    AttendanceRecordStatus Status,
    AttendanceSourceType SourceType,
    AttendanceSyncStatus SyncStatus,
    bool IsIncompleteFlagged,
    DateTimeOffset? IncompleteFlaggedAtUtc,
    DateTimeOffset? IncompleteManagerNotifiedAtUtc,
    bool IsTemporary,
    Guid? RegisteredBySupervisorUserId,
    string? RegisteredBySupervisorUsername,
    string? TemporaryRegistrationReason,
    DateTimeOffset? TemporaryRegisteredAtUtc,
    bool RequiresManagerApproval,
    Guid? ApprovedByManagerUserId,
    string? ApprovedByManagerUsername,
    DateTimeOffset? ManagerDecisionAtUtc,
    string? ManagerDecisionNotes,
    Guid? AssignedShiftId,
    ShiftLinkStatus ShiftLinkStatus,
    string ShiftEvaluationNote,
    IReadOnlyList<AttendanceEventDto> Events,
    IReadOnlyList<AttendanceCorrectionRequestDto> CorrectionRequests,
    IReadOnlyList<AttendanceReviewDto> Reviews,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc);

// Correction Requests
public sealed record CreateAttendanceCorrectionRequest(
    Guid AttendanceRecordId,
    DateTimeOffset? ProposedCheckInUtc,
    DateTimeOffset? ProposedCheckOutUtc,
    string Reason);

public sealed record AttendanceDecisionRequest(
    bool Approve,
    string Comment);

// Incomplete Attendance Resolution
public sealed record ResolveIncompleteAttendanceRequest(
    DateTimeOffset? ResolvedCheckOutUtc,
    string Comment);

// Supervisor Temporary Registration
public sealed record SupervisorTemporaryAttendanceRequest(
    Guid EmployeeId,
    DateTimeOffset ProposedCheckInUtc,
    DateTimeOffset? ProposedCheckOutUtc,
    string Reason,
    string? IdempotencyKey = null);

// Attendance Devices (Metadata & Future Biometric Readiness — NEVER raw biometric templates)
public sealed record RegisterAttendanceDeviceRequest(
    string DeviceCode,
    string Name,
    AttendanceDeviceKind Kind,
    DevicePlatform Platform = DevicePlatform.Android,
    string? LocationLabel = null,
    bool SupportsFaceRecognition = false,
    bool SupportsLivenessCheck = false,
    bool SupportsFingerprint = false,
    string? BiometricProviderName = null,
    Guid? LinkedUserDeviceId = null);

public sealed record RevokeAttendanceDeviceRequest(string Reason);

public sealed record AttendanceDeviceDto(
    Guid Id,
    Guid? LinkedUserDeviceId,
    string DeviceCode,
    string Name,
    AttendanceDeviceKind Kind,
    DevicePlatform Platform,
    string? LocationLabel,
    bool SupportsFaceRecognition,
    bool SupportsLivenessCheck,
    bool SupportsFingerprint,
    string? BiometricProviderName,
    bool IsAuthorized,
    bool IsRevoked,
    DateTimeOffset? RevokedAtUtc,
    string? RevocationReason,
    DateTimeOffset? LastSeenAtUtc,
    DateTimeOffset CreatedAtUtc);
