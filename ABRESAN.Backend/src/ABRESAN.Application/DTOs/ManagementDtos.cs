using ABRESAN.Domain.Common;
using ABRESAN.Domain.Enums;

namespace ABRESAN.Application.DTOs;

public sealed record PaginationQuery(
    int Page = 1,
    int PageSize = 20,
    string? Search = null,
    string? SortBy = null,
    bool SortDescending = true)
{
    public int NormalizedPage => Page < 1 ? 1 : Page;
    public int NormalizedPageSize => PageSize switch
    {
        < 1 => 20,
        > 100 => 100,
        _ => PageSize
    };
}

// Users
public sealed record UserSummaryDto(
    Guid Id,
    string Username,
    string PhoneNumber,
    bool IsActive,
    bool IsPhoneVerified,
    int FailedLoginAttempts,
    DateTimeOffset? LockoutEndUtc,
    DateTimeOffset? LastLoginAtUtc,
    IReadOnlyCollection<string> Roles,
    DateTimeOffset CreatedAtUtc);

public sealed record UserDetailDto(
    Guid Id,
    string Username,
    string PhoneNumber,
    string? Email,
    bool IsActive,
    bool IsPhoneVerified,
    bool MustChangePassword,
    int FailedLoginAttempts,
    DateTimeOffset? LockoutEndUtc,
    DateTimeOffset? LastLoginAtUtc,
    string? LastLoginIp,
    IReadOnlyCollection<string> Roles,
    IReadOnlyCollection<string> Permissions,
    Guid? EmployeeId,
    string? PersonnelCode,
    DateTimeOffset CreatedAtUtc);

public sealed record UpdateUserRolesRequest(
    IReadOnlyList<string> RoleCodes,
    string Reason);

public sealed record ToggleUserStatusRequest(
    bool IsActive,
    string Reason);

// Employees
public sealed record EmployeeSummaryDto(
    Guid Id,
    string PersonnelCode,
    Guid? UserId,
    string FirstName,
    string LastName,
    string MobileNumber,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? WorkGroupId,
    string? WorkGroupName,
    Guid? PositionId,
    string? PositionTitle,
    EmploymentStatus Status,
    DateTimeOffset HireDateUtc,
    DateTimeOffset? TerminationDateUtc);

public sealed record EmployeeDetailDto(
    Guid Id,
    string PersonnelCode,
    Guid? UserId,
    string? Username,
    string FirstName,
    string LastName,
    string? NationalCode,
    string MobileNumber,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? WorkGroupId,
    string? WorkGroupName,
    Guid? PositionId,
    string? PositionTitle,
    EmploymentStatus Status,
    DateTimeOffset HireDateUtc,
    DateTimeOffset? TerminationDateUtc,
    string? TerminationReason,
    bool IsArchived,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc);

public sealed record CreateEmployeeRequest(
    string? PersonnelCode,
    string FirstName,
    string LastName,
    string? NationalCode,
    string MobileNumber,
    Guid? DepartmentId,
    Guid? WorkGroupId,
    Guid? PositionId,
    DateTimeOffset? HireDateUtc,
    Guid? ExistingUserId);

public sealed record UpdateEmployeeRequest(
    string FirstName,
    string LastName,
    string? NationalCode,
    string MobileNumber,
    Guid? DepartmentId,
    Guid? WorkGroupId,
    Guid? PositionId,
    string Reason);

public sealed record TerminateEmployeeRequest(
    string Reason,
    DateTimeOffset? EffectiveAtUtc);

public sealed record EmployeeStatusHistoryDto(
    Guid Id,
    EmploymentStatus PreviousStatus,
    EmploymentStatus NewStatus,
    string Reason,
    Guid ChangedByUserId,
    DateTimeOffset ChangedAtUtc);

// Organization & Invitations
public sealed record DepartmentDto(
    Guid Id,
    string Code,
    string Name,
    Guid? ParentDepartmentId,
    Guid? SupervisorEmployeeId,
    bool IsActive);

public sealed record CreateDepartmentRequest(
    string Code,
    string Name,
    Guid? ParentDepartmentId,
    Guid? SupervisorEmployeeId);

public sealed record WorkGroupDto(
    Guid Id,
    string Code,
    string Name,
    Guid DepartmentId,
    string DepartmentName,
    Guid? SupervisorEmployeeId,
    bool IsActive);

public sealed record CreateWorkGroupRequest(
    string Code,
    string Name,
    Guid DepartmentId,
    Guid? SupervisorEmployeeId);

public sealed record PositionDto(
    Guid Id,
    string Code,
    string Title,
    Guid DepartmentId,
    string DepartmentName,
    bool IsActive);

public sealed record CreatePositionRequest(
    string Code,
    string Title,
    Guid DepartmentId);

public sealed record CreateInvitationRequest(
    string MobileNumber,
    string? PersonnelCode,
    string TargetRoleCode,
    Guid? DepartmentId,
    Guid? WorkGroupId,
    Guid? PositionId,
    int ExpiresInHours = 72);

public sealed record CreatedInvitationResponse(
    Guid Id,
    string InvitationCodePlaintext,
    string MobileNumber,
    string? PersonnelCode,
    string TargetRoleCode,
    DateTimeOffset ExpiresAtUtc);

public sealed record InvitationSummaryDto(
    Guid Id,
    string MobileNumber,
    string? PersonnelCode,
    string TargetRoleCode,
    Guid? DepartmentId,
    Guid? WorkGroupId,
    Guid? PositionId,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? UsedAtUtc,
    bool IsRevoked,
    DateTimeOffset CreatedAtUtc);

// Audit Logs (Read-Only DTO)
public sealed record AuditLogDto(
    Guid Id,
    Guid? ActorUserId,
    string? ActorUsername,
    string? ActorRolesSnapshot,
    string ActionType,
    string EntityName,
    string? RecordId,
    string? OldValuesJson,
    string? NewValuesJson,
    string? Reason,
    DateTimeOffset OccurredAtUtc,
    string RequestId,
    string? CorrelationId,
    string? ClientIpAddress,
    string? HttpMethod,
    string? RequestPath,
    int? StatusCode,
    bool IsSecurityEvent);

public sealed record AuditLogFilterQuery(
    int Page = 1,
    int PageSize = 25,
    Guid? ActorUserId = null,
    string? ActionType = null,
    string? EntityName = null,
    bool? IsSecurityEvent = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    bool SortDescending = true);

// System Settings & Diagnostics
public sealed record SystemSettingDto(
    Guid Id,
    string Key,
    string Value,
    string ValueType,
    string Category,
    string Description,
    bool IsSecret,
    DateTimeOffset? UpdatedAtUtc);

public sealed record UpsertSystemSettingRequest(
    string Key,
    string Value,
    string ValueType,
    string Category,
    string Description,
    bool IsSecret,
    string Reason);

public sealed record NetworkDiagnosticsDto(
    string? ResolvedClientIp,
    bool IsViaTrustedProxy,
    string Zone,
    bool IsAllowedForStandardAttendance,
    bool IsAllowedForManagerRemoteAccess,
    string ReasonCode,
    DateTimeOffset ServerUtcNow,
    string DisplayTimeZoneId);

public sealed record SystemOverviewDto(
    string ApplicationName,
    string Environment,
    DateTimeOffset ServerUtcNow,
    string DisplayTimeZoneId,
    OtpStatusResponse OtpStatus,
    IReadOnlyList<SystemModuleDescriptor> Modules);
