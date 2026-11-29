using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ABRESAN.Infrastructure.Persistence;

public sealed class AbresanDbContext : DbContext, IAbresanDbContext
{
    public AbresanDbContext(DbContextOptions<AbresanDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<WorkGroup> WorkGroups => Set<WorkGroup>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeeStatusHistory> EmployeeStatusHistories => Set<EmployeeStatusHistory>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    // Attendance Module
    public DbSet<AttendanceDevice> AttendanceDevices => Set<AttendanceDevice>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<AttendanceEvent> AttendanceEvents => Set<AttendanceEvent>();
    public DbSet<AttendanceSyncRecord> AttendanceSyncRecords => Set<AttendanceSyncRecord>();
    public DbSet<AttendanceCorrectionRequest> AttendanceCorrectionRequests => Set<AttendanceCorrectionRequest>();
    public DbSet<AttendanceReview> AttendanceReviews => Set<AttendanceReview>();

    public Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
        where TResult : Result
    {
        var strategy = Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
            var result = await operation(cancellationToken);
            if (result.IsSuccess)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return result;
        });
    }

    public async Task AcquireEmployeeAttendanceLockAsync(Guid employeeId, CancellationToken cancellationToken = default)
    {
        var bytes = employeeId.ToByteArray();
        var high = BitConverter.ToInt64(bytes, 0);
        var low = BitConverter.ToInt64(bytes, 8);
        var lockKey = high ^ low;

        await Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({lockKey})",
            cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasSequence<long>("personnel_code_seq").StartsAt(1001).IncrementsBy(1);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AbresanDbContext).Assembly);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnforceImmutabilityAndRetentionInvariants();
        return base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges()
    {
        EnforceImmutabilityAndRetentionInvariants();
        return base.SaveChanges();
    }

    private void EnforceImmutabilityAndRetentionInvariants()
    {
        var mutatedAuditLog = ChangeTracker.Entries<AuditLog>()
            .Any(e => e.State is EntityState.Modified or EntityState.Deleted);

        if (mutatedAuditLog)
        {
            throw new InvalidOperationException(
                "AuditLog entries are strictly append-only and cannot be modified or deleted.");
        }

        var hardDeletedEmployee = ChangeTracker.Entries<Employee>()
            .Any(e => e.State == EntityState.Deleted);

        if (hardDeletedEmployee)
        {
            throw new InvalidOperationException(
                "Employee records cannot be hard-deleted. Use controlled termination/archiving instead.");
        }

        var mutatedAttendanceLedger = ChangeTracker.Entries()
            .Any(e =>
                (e.Entity is AttendanceEvent or AttendanceReview) &&
                e.State is EntityState.Modified or EntityState.Deleted);

        if (mutatedAttendanceLedger)
        {
            throw new InvalidOperationException(
                "AttendanceEvent and AttendanceReview entries are strictly append-only and cannot be modified or deleted.");
        }

        var hardDeletedAttendance = ChangeTracker.Entries()
            .Any(e =>
                (e.Entity is AttendanceRecord or AttendanceCorrectionRequest or AttendanceSyncRecord) &&
                e.State == EntityState.Deleted);

        if (hardDeletedAttendance)
        {
            throw new InvalidOperationException(
                "Attendance records, correction requests, and sync records cannot be hard-deleted.");
        }
    }
}
