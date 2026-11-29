using System.Net;
using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Entities;
using ABRESAN.Domain.Enums;
using ABRESAN.Infrastructure.Persistence;
using ABRESAN.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ABRESAN.Tests;

public sealed class DatabaseAndMigrationTests : IAsyncLifetime
{
    private readonly AbresanTestFactory _factory = new();

    public Task InitializeAsync() => _factory.InitializeAsync();
    public Task DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task HealthReady_ShouldConfirmPostgreSqlConnectivity_Migrations_And_ZeroOperationalSeedData()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();

        var appliedMigrations = await db.Database.GetAppliedMigrationsAsync();
        Assert.Contains(appliedMigrations, m => m.Contains("InitialCoreSchema", StringComparison.Ordinal));
        Assert.Contains(appliedMigrations, m => m.Contains("AddAttendanceModule", StringComparison.Ordinal));

        // Verify ONLY static Roles and Permissions were seeded (zero fake users, employees, devices, invitations, or attendance).
        var roleCount = await db.Roles.CountAsync();
        var permissionCount = await db.Permissions.CountAsync();
        Assert.Equal(5, roleCount);
        Assert.True(permissionCount >= 23);

        Assert.Equal(0, await db.Users.CountAsync());
        Assert.Equal(0, await db.Employees.CountAsync());
        Assert.Equal(0, await db.Devices.CountAsync());
        Assert.Equal(0, await db.Invitations.CountAsync());
        Assert.Equal(0, await db.AttendanceDevices.CountAsync());
        Assert.Equal(0, await db.AttendanceRecords.CountAsync());
        Assert.Equal(0, await db.AttendanceEvents.CountAsync());
        Assert.Equal(0, await db.AttendanceSyncRecords.CountAsync());
        Assert.Equal(0, await db.AttendanceCorrectionRequests.CountAsync());
        Assert.Equal(0, await db.AttendanceReviews.CountAsync());
    }

    [Fact]
    public async Task AuditLog_ShouldRejectUpdatesAndDeletionsAtDbContextAndDatabaseLevel()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();

        var log = new AuditLog
        {
            ActionType = "TEST_IMMUTABILITY_CHECK",
            EntityName = "System",
            RecordId = "1",
            OccurredAtUtc = DateTimeOffset.UtcNow,
            RequestId = "test-req-1",
            IsSecurityEvent = true
        };

        db.AuditLogs.Add(log);
        await db.SaveChangesAsync();

        // 1. DbContext-level guard against UPDATE and DELETE
        log.Reason = "Tampered";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.Entry(log).State = EntityState.Unchanged;

        db.AuditLogs.Remove(log);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.Entry(log).State = EntityState.Unchanged;

        // 2. Raw PostgreSQL trigger guard (defense-in-depth for both UPDATE and DELETE)
        await Assert.ThrowsAnyAsync<Exception>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"UPDATE audit_logs SET \"Reason\" = 'SQL_TAMPER' WHERE \"Id\" = {log.Id}"));

        await Assert.ThrowsAnyAsync<Exception>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM audit_logs WHERE \"Id\" = {log.Id}"));

        // Confirm original record remains untouched
        var persisted = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Id == log.Id);
        Assert.Equal("TEST_IMMUTABILITY_CHECK", persisted.ActionType);
        Assert.Null(persisted.Reason);
    }

    [Fact]
    public async Task Employee_ShouldPreventHardDeletionAndEnforceUniquePersonnelCode()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();

        var emp1 = new Employee
        {
            PersonnelCode = "UNIQ-9001",
            FirstName = "کاربر",
            LastName = "یک",
            MobileNumber = "09120000001",
            HireDateUtc = DateTimeOffset.UtcNow,
            Status = EmploymentStatus.Active,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        db.Employees.Add(emp1);
        await db.SaveChangesAsync();

        // Hard delete must throw
        db.Employees.Remove(emp1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.Entry(emp1).State = EntityState.Unchanged;

        // Duplicate PersonnelCode must violate unique index
        var emp2 = new Employee
        {
            PersonnelCode = "UNIQ-9001",
            FirstName = "کاربر",
            LastName = "دو",
            MobileNumber = "09120000002",
            HireDateUtc = DateTimeOffset.UtcNow,
            Status = EmploymentStatus.Active,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        db.Employees.Add(emp2);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task PersonnelCodeGenerator_ShouldProduceSequentialCodesInsideRetryingTransaction()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAbresanDbContext>();
        var generator = scope.ServiceProvider.GetRequiredService<IPersonnelCodeGenerator>();

        var result = await db.ExecuteInTransactionAsync(async ct =>
        {
            var first = await generator.GenerateNextAsync(ct);
            var second = await generator.GenerateNextAsync(ct);
            return Result.Success((first, second));
        });

        Assert.True(result.IsSuccess);
        Assert.Equal("ABR-01001", result.Value.first);
        Assert.Equal("ABR-01002", result.Value.second);
    }
}
