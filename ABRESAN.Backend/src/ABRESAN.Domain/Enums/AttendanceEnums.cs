namespace ABRESAN.Domain.Enums;

public enum AttendanceEventType
{
    CheckIn = 1,
    CheckOut = 2
}

public enum AttendanceRecordStatus
{
    Open = 1,
    Completed = 2,
    Incomplete = 3,
    PendingManagerApproval = 4,
    Corrected = 5,
    Rejected = 6
}

public enum AttendanceSourceType
{
    EmployeeMobileApp = 1,
    OfflineMobileSync = 2,
    SupervisorTemporary = 3,
    DedicatedTerminal = 4
}

public enum AttendanceSyncStatus
{
    SyncedRealtime = 1,
    PendingSync = 2,
    SyncedFromOffline = 3,
    DuplicateIgnored = 4,
    SyncRejected = 5
}

public enum AttendanceVerificationMethod
{
    AppSessionOnly = 1,
    FaceRecognition = 2,
    FaceWithLiveness = 3,
    Fingerprint = 4,
    HybridBiometric = 5
}

public enum AttendanceVerificationOutcome
{
    Verified = 1,
    NotConfigured = 2,
    Failed = 3,
    BypassedBySupervisor = 4
}

public enum AttendanceDeviceKind
{
    EmployeeMobileDevice = 1,
    SupervisorMobileDevice = 2,
    FactoryKioskTerminal = 3,
    BiometricTerminal = 4
}

public enum AttendanceCorrectionStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3
}

public enum AttendanceReviewType
{
    TemporaryEntryApproval = 1,
    IncompleteRecordResolution = 2,
    CorrectionRequestDecision = 3,
    OfflineSyncVerification = 4
}

public enum AttendanceReviewDecision
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Resolved = 4
}

/// <summary>
/// Explicit shift link state so Attendance NEVER fabricates working hours, tardiness,
/// absence, or overtime before a real shift is assigned by the future Shift Management module.
/// </summary>
public enum ShiftLinkStatus
{
    Unassigned = 0,
    ShiftAssigned = 1
}
