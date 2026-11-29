using ABRESAN.Domain.Common;
using ABRESAN.Domain.Enums;

namespace ABRESAN.Domain.Entities;

/// <summary>
/// Represents an authorized device/terminal capable of submitting attendance events
/// (employee/supervisor mobile client or future dedicated factory/biometric kiosk).
/// Raw biometric templates (fingerprints/face vectors) are NEVER stored here.
/// </summary>
public sealed class AttendanceDevice : BaseEntity
{
    public Guid? LinkedUserDeviceId { get; set; }
    public Device? LinkedUserDevice { get; set; }

    public string DeviceCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AttendanceDeviceKind Kind { get; set; } = AttendanceDeviceKind.EmployeeMobileDevice;
    public DevicePlatform Platform { get; set; } = DevicePlatform.Unknown;
    public string? LocationLabel { get; set; }

    public bool SupportsFaceRecognition { get; set; }
    public bool SupportsLivenessCheck { get; set; }
    public bool SupportsFingerprint { get; set; }

    /// <summary>
    /// Null until an actual external/hardware biometric verification provider is integrated.
    /// </summary>
    public string? BiometricProviderName { get; set; }

    public bool IsAuthorized { get; set; } = true;
    public bool IsRevoked { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public string? RevocationReason { get; set; }
    public DateTimeOffset? LastSeenAtUtc { get; set; }
}

/// <summary>
/// Primary daily/session attendance record for an employee.
/// Hard deletion is strictly prohibited at both DbContext and PostgreSQL trigger layers.
/// Shift-based calculations (working hours, tardiness, absence, overtime) are intentionally
/// NOT fabricated when ShiftLinkStatus is Unassigned.
/// </summary>
public sealed class AttendanceRecord : BaseEntity
{
    public Guid EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;

    /// <summary>
    /// Authoritative attendance calendar date in Asia/Tehran display timezone, derived by server from UTC.
    /// </summary>
    public DateOnly AttendanceDateIran { get; set; }

    /// <summary>
    /// Authoritative server-assigned UTC check-in timestamp.
    /// </summary>
    public DateTimeOffset? CheckInUtc { get; set; }

    /// <summary>
    /// Authoritative server-assigned UTC check-out timestamp.
    /// </summary>
    public DateTimeOffset? CheckOutUtc { get; set; }

    /// <summary>
    /// Claimed device timestamp for offline-buffered check-in (informational only; never replaces server time silently).
    /// </summary>
    public DateTimeOffset? CheckInClaimedDeviceUtc { get; set; }

    /// <summary>
    /// Claimed device timestamp for offline-buffered check-out (informational only).
    /// </summary>
    public DateTimeOffset? CheckOutClaimedDeviceUtc { get; set; }

    public AttendanceRecordStatus Status { get; set; } = AttendanceRecordStatus.Open;
    public AttendanceSourceType SourceType { get; set; } = AttendanceSourceType.EmployeeMobileApp;
    public AttendanceSyncStatus SyncStatus { get; set; } = AttendanceSyncStatus.SyncedRealtime;

    // Incomplete attendance tracking (missing checkout is NEVER auto-completed or deleted)
    public bool IsIncompleteFlagged { get; set; }
    public DateTimeOffset? IncompleteFlaggedAtUtc { get; set; }
    public DateTimeOffset? IncompleteManagerNotifiedAtUtc { get; set; }

    // Supervisor emergency temporary registration & GM approval workflow
    public bool IsTemporary { get; set; }
    public Guid? RegisteredBySupervisorUserId { get; set; }
    public User? RegisteredBySupervisorUser { get; set; }
    public string? TemporaryRegistrationReason { get; set; }
    public DateTimeOffset? TemporaryRegisteredAtUtc { get; set; }

    public bool RequiresManagerApproval { get; set; }
    public Guid? ApprovedByManagerUserId { get; set; }
    public User? ApprovedByManagerUser { get; set; }
    public DateTimeOffset? ManagerDecisionAtUtc { get; set; }
    public string? ManagerDecisionNotes { get; set; }

    // Shift module integration boundary (no fake shift assumptions)
    public Guid? AssignedShiftId { get; set; }
    public ShiftLinkStatus ShiftLinkStatus { get; set; } = ShiftLinkStatus.Unassigned;
    public string ShiftEvaluationNote { get; set; } =
        "شیفت کاری تخصیص داده نشده است؛ محاسبه ساعت کاری، تأخیر، غیبت یا اضافه‌کاری انجام نشده است.";

    public ICollection<AttendanceEvent> Events { get; set; } = new List<AttendanceEvent>();
    public ICollection<AttendanceCorrectionRequest> CorrectionRequests { get; set; } = new List<AttendanceCorrectionRequest>();
    public ICollection<AttendanceReview> Reviews { get; set; } = new List<AttendanceReview>();
}

/// <summary>
/// Strictly append-only punch event ledger (CheckIn / CheckOut, online or offline synced).
/// Updates and deletions are blocked at both DbContext and PostgreSQL trigger layers.
/// </summary>
public sealed class AttendanceEvent : BaseEntity
{
    public Guid AttendanceRecordId { get; set; }
    public AttendanceRecord AttendanceRecord { get; set; } = null!;

    public Guid EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;

    public Guid? AttendanceDeviceId { get; set; }
    public AttendanceDevice? AttendanceDevice { get; set; }

    public AttendanceEventType EventType { get; set; }
    public AttendanceSourceType SourceType { get; set; }

    /// <summary>
    /// Client- or server-generated unique event identifier preserved across offline retries.
    /// </summary>
    public string ClientEventId { get; set; } = string.Empty;

    /// <summary>
    /// Unique idempotency key per punch operation.
    /// </summary>
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>
    /// Authoritative UTC timestamp assigned by server upon processing.
    /// </summary>
    public DateTimeOffset ServerRecordedAtUtc { get; set; }

    /// <summary>
    /// Optional claimed device UTC timestamp (for offline-buffered events).
    /// </summary>
    public DateTimeOffset? DeviceClaimedAtUtc { get; set; }

    public NetworkZone NetworkZone { get; set; }
    public string? ResolvedClientIp { get; set; }
    public bool IsViaTrustedProxy { get; set; }
    public string NetworkPolicyReason { get; set; } = string.Empty;

    // Verification metadata (ready for future biometric adapters; NEVER stores raw biometric data)
    public AttendanceVerificationMethod VerificationMethod { get; set; } = AttendanceVerificationMethod.AppSessionOnly;
    public AttendanceVerificationOutcome VerificationOutcome { get; set; } = AttendanceVerificationOutcome.Verified;
    public string? VerificationProvider { get; set; }
    public decimal? VerificationConfidenceScore { get; set; }
    public string? VerificationReferenceId { get; set; }

    public AttendanceSyncStatus SyncStatus { get; set; } = AttendanceSyncStatus.SyncedRealtime;
    public string RequestId { get; set; } = string.Empty;
    public string? Notes { get; set; }
}

/// <summary>
/// Tracks every offline-buffered event synced from a client device, separating device claimed time
/// from authoritative server receipt time and guaranteeing deduplication by (EmployeeId, ClientEventId).
/// </summary>
public sealed class AttendanceSyncRecord : BaseEntity
{
    public Guid EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;

    public Guid? AttendanceDeviceId { get; set; }
    public AttendanceDevice? AttendanceDevice { get; set; }

    public Guid? AttendanceEventId { get; set; }
    public AttendanceEvent? AttendanceEvent { get; set; }

    public string ClientEventId { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public AttendanceEventType EventType { get; set; }

    public DateTimeOffset DeviceClaimedAtUtc { get; set; }
    public DateTimeOffset ServerReceivedAtUtc { get; set; }

    public AttendanceSyncStatus SyncStatus { get; set; }
    public int AttemptCount { get; set; } = 1;
    public DateTimeOffset LastAttemptAtUtc { get; set; }
    public string? RejectionReason { get; set; }

    public NetworkZone NetworkZoneAtSync { get; set; }
    public string? ResolvedClientIpAtSync { get; set; }
    public string RequestId { get; set; } = string.Empty;
}

/// <summary>
/// Employee-submitted request to correct their own attendance record.
/// Routed to General Managers; approval by any one of the up-to-3 General Managers finalizes the update.
/// </summary>
public sealed class AttendanceCorrectionRequest : BaseEntity
{
    public Guid AttendanceRecordId { get; set; }
    public AttendanceRecord AttendanceRecord { get; set; } = null!;

    public Guid EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;

    public Guid RequestedByUserId { get; set; }
    public User RequestedByUser { get; set; } = null!;

    public DateTimeOffset? OriginalCheckInUtc { get; set; }
    public DateTimeOffset? OriginalCheckOutUtc { get; set; }
    public DateTimeOffset? ProposedCheckInUtc { get; set; }
    public DateTimeOffset? ProposedCheckOutUtc { get; set; }

    public string Reason { get; set; } = string.Empty;
    public AttendanceCorrectionStatus Status { get; set; } = AttendanceCorrectionStatus.Pending;
    public DateTimeOffset RequestedAtUtc { get; set; }

    public Guid? ReviewedByManagerUserId { get; set; }
    public User? ReviewedByManagerUser { get; set; }
    public string? ReviewedByManagerUsername { get; set; }
    public DateTimeOffset? ReviewedAtUtc { get; set; }
    public string? ManagerComment { get; set; }
}

/// <summary>
/// Strictly append-only managerial review ledger recording decisions on temporary registrations,
/// correction requests, and incomplete attendance resolutions.
/// </summary>
public sealed class AttendanceReview : BaseEntity
{
    public Guid AttendanceRecordId { get; set; }
    public AttendanceRecord AttendanceRecord { get; set; } = null!;

    public Guid? CorrectionRequestId { get; set; }
    public AttendanceCorrectionRequest? CorrectionRequest { get; set; }

    public AttendanceReviewType ReviewType { get; set; }
    public AttendanceReviewDecision Decision { get; set; }

    public Guid ReviewerUserId { get; set; }
    public User ReviewerUser { get; set; } = null!;
    public string ReviewerUsername { get; set; } = string.Empty;
    public string ReviewerRoleSnapshot { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;
    public string? PreviousStateJson { get; set; }
    public string? NewStateJson { get; set; }
    public DateTimeOffset ReviewedAtUtc { get; set; }

    public NetworkZone NetworkZone { get; set; }
    public string? ResolvedClientIp { get; set; }
    public string RequestId { get; set; } = string.Empty;
}
