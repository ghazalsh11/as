using ABRESAN.Domain.Common;
using ABRESAN.Domain.Contracts;
using ABRESAN.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ABRESAN.Application.Common.Interfaces;

public interface IAbresanDbContext
{
    DbSet<User> Users { get; }
    DbSet<Role> Roles { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<Device> Devices { get; }
    DbSet<Department> Departments { get; }
    DbSet<WorkGroup> WorkGroups { get; }
    DbSet<Position> Positions { get; }
    DbSet<Employee> Employees { get; }
    DbSet<EmployeeStatusHistory> EmployeeStatusHistories { get; }
    DbSet<Invitation> Invitations { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<SystemSetting> SystemSettings { get; }
    DbSet<IdempotencyRecord> IdempotencyRecords { get; }

    // Attendance Module
    DbSet<AttendanceDevice> AttendanceDevices { get; }
    DbSet<AttendanceRecord> AttendanceRecords { get; }
    DbSet<AttendanceEvent> AttendanceEvents { get; }
    DbSet<AttendanceSyncRecord> AttendanceSyncRecords { get; }
    DbSet<AttendanceCorrectionRequest> AttendanceCorrectionRequests { get; }
    DbSet<AttendanceReview> AttendanceReviews { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes an operation inside an EF Core ExecutionStrategy-wrapped database transaction.
    /// Commits only when the returned Result succeeds; rolls back cleanly on business failure or exception.
    /// </summary>
    Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
        where TResult : Result;

    /// <summary>
    /// Acquires a PostgreSQL transaction-scoped advisory lock (pg_advisory_xact_lock) for the given employee
    /// to serialize concurrent punch/sync operations without table-wide locking.
    /// Must be invoked inside an active transaction.
    /// </summary>
    Task AcquireEmployeeAttendanceLockAsync(Guid employeeId, CancellationToken cancellationToken = default);
}

public interface IPasswordHasher
{
    string HashPassword(string password);
    bool VerifyPassword(string password, string encodedHash);
}

public sealed record IssuedTokenPair(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAtUtc,
    string RefreshTokenPlaintext,
    string RefreshTokenHash,
    DateTimeOffset RefreshTokenExpiresAtUtc,
    string TokenFamilyId);

public interface ITokenService
{
    IssuedTokenPair IssueTokenPair(
        User user,
        IReadOnlyCollection<string> roleCodes,
        IReadOnlyCollection<string> permissionCodes,
        string? existingFamilyId = null);

    string ComputeSha256Hash(string rawValue);
    string GenerateSecureCode(int byteLength = 24);
}

public interface ICurrentUserService
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    string? Username { get; }
    string? SecurityStamp { get; }
    IReadOnlyCollection<string> Roles { get; }
    IReadOnlyCollection<string> Permissions { get; }
    string RequestId { get; }
    string? CorrelationId { get; }
    string? ClientIpAddress { get; }
    string? UserAgent { get; }
    string? HttpMethod { get; }
    string? RequestPath { get; }
    NetworkAccessEvaluation NetworkEvaluation { get; }
    bool HasRole(string roleCode);
    bool HasPermission(string permissionCode);
}

public sealed record AuditEntryInput(
    string ActionType,
    string EntityName,
    string? RecordId,
    object? OldValues = null,
    object? NewValues = null,
    string? Reason = null,
    bool IsSecurityEvent = false,
    Guid? OverrideActorUserId = null,
    string? OverrideActorUsername = null,
    int? StatusCode = null);

public interface IAuditLogService
{
    Task WriteAsync(AuditEntryInput entry, CancellationToken cancellationToken = default);
}

public interface IPersonnelCodeGenerator
{
    Task<string> GenerateNextAsync(CancellationToken cancellationToken = default);
}
