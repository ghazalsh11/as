using ABRESAN.Domain.Common;
using ABRESAN.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ABRESAN.Infrastructure.Persistence.Configurations;

internal static class ConfigurationExtensions
{
    public static void ConfigureBaseEntity<TEntity>(this EntityTypeBuilder<TEntity> builder)
        where TEntity : BaseEntity
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.CreatedAtUtc).IsRequired();
        builder.Property(e => e.Version)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();
    }
}

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.ConfigureBaseEntity();

        builder.Property(u => u.Username).IsRequired().HasMaxLength(64);
        builder.Property(u => u.NormalizedUsername).IsRequired().HasMaxLength(64);
        builder.Property(u => u.PhoneNumber).IsRequired().HasMaxLength(20);
        builder.Property(u => u.Email).HasMaxLength(256);
        builder.Property(u => u.NormalizedEmail).HasMaxLength(256);
        builder.Property(u => u.PasswordHash).IsRequired().HasMaxLength(512);
        builder.Property(u => u.SecurityStamp).IsRequired().HasMaxLength(64);
        builder.Property(u => u.LastLoginIp).HasMaxLength(64);

        builder.HasIndex(u => u.NormalizedUsername).IsUnique();
        builder.HasIndex(u => u.PhoneNumber);
        builder.HasIndex(u => u.IsActive);
    }
}

public sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("roles");
        builder.ConfigureBaseEntity();

        builder.Property(r => r.Code).IsRequired().HasMaxLength(64);
        builder.Property(r => r.NameFa).IsRequired().HasMaxLength(100);
        builder.Property(r => r.Description).IsRequired().HasMaxLength(500);

        builder.HasIndex(r => r.Code).IsUnique();
    }
}

public sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> builder)
    {
        builder.ToTable("permissions");
        builder.ConfigureBaseEntity();

        builder.Property(p => p.Code).IsRequired().HasMaxLength(100);
        builder.Property(p => p.Module).IsRequired().HasMaxLength(64);
        builder.Property(p => p.NameFa).IsRequired().HasMaxLength(150);

        builder.HasIndex(p => p.Code).IsUnique();
        builder.HasIndex(p => p.Module);
    }
}

public sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> builder)
    {
        builder.ToTable("user_roles");
        builder.HasKey(ur => new { ur.UserId, ur.RoleId });

        builder.HasOne(ur => ur.User)
            .WithMany(u => u.UserRoles)
            .HasForeignKey(ur => ur.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(ur => ur.Role)
            .WithMany(r => r.UserRoles)
            .HasForeignKey(ur => ur.RoleId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("role_permissions");
        builder.HasKey(rp => new { rp.RoleId, rp.PermissionId });

        builder.HasOne(rp => rp.Role)
            .WithMany(r => r.RolePermissions)
            .HasForeignKey(rp => rp.RoleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(rp => rp.Permission)
            .WithMany(p => p.RolePermissions)
            .HasForeignKey(rp => rp.PermissionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");
        builder.ConfigureBaseEntity();

        builder.Property(rt => rt.TokenHash).IsRequired().HasMaxLength(128);
        builder.Property(rt => rt.TokenFamilyId).IsRequired().HasMaxLength(64);
        builder.Property(rt => rt.CreatedByIp).HasMaxLength(64);
        builder.Property(rt => rt.UserAgent).HasMaxLength(512);
        builder.Property(rt => rt.RevocationReason).HasMaxLength(256);
        builder.Property(rt => rt.ReplacedByTokenHash).HasMaxLength(128);

        builder.HasIndex(rt => rt.TokenHash).IsUnique();
        builder.HasIndex(rt => new { rt.UserId, rt.RevokedAtUtc, rt.ExpiresAtUtc });
        builder.HasIndex(rt => rt.TokenFamilyId);

        builder.HasOne(rt => rt.User)
            .WithMany(u => u.RefreshTokens)
            .HasForeignKey(rt => rt.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(rt => rt.Device)
            .WithMany()
            .HasForeignKey(rt => rt.DeviceId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DeviceConfiguration : IEntityTypeConfiguration<Device>
{
    public void Configure(EntityTypeBuilder<Device> builder)
    {
        builder.ToTable("devices");
        builder.ConfigureBaseEntity();

        builder.Property(d => d.DeviceIdentifier).IsRequired().HasMaxLength(128);
        builder.Property(d => d.DeviceName).IsRequired().HasMaxLength(128);
        builder.Property(d => d.AppVersion).HasMaxLength(32);

        builder.HasIndex(d => new { d.UserId, d.DeviceIdentifier }).IsUnique();

        builder.HasOne(d => d.User)
            .WithMany(u => u.Devices)
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.ToTable("departments");
        builder.ConfigureBaseEntity();

        builder.Property(d => d.Code).IsRequired().HasMaxLength(32);
        builder.Property(d => d.Name).IsRequired().HasMaxLength(120);

        builder.HasIndex(d => d.Code).IsUnique();

        builder.HasOne(d => d.ParentDepartment)
            .WithMany(d => d.SubDepartments)
            .HasForeignKey(d => d.ParentDepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class WorkGroupConfiguration : IEntityTypeConfiguration<WorkGroup>
{
    public void Configure(EntityTypeBuilder<WorkGroup> builder)
    {
        builder.ToTable("work_groups");
        builder.ConfigureBaseEntity();

        builder.Property(w => w.Code).IsRequired().HasMaxLength(32);
        builder.Property(w => w.Name).IsRequired().HasMaxLength(120);

        builder.HasIndex(w => w.Code).IsUnique();
        builder.HasIndex(w => w.DepartmentId);

        builder.HasOne(w => w.Department)
            .WithMany(d => d.WorkGroups)
            .HasForeignKey(w => w.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PositionConfiguration : IEntityTypeConfiguration<Position>
{
    public void Configure(EntityTypeBuilder<Position> builder)
    {
        builder.ToTable("positions");
        builder.ConfigureBaseEntity();

        builder.Property(p => p.Code).IsRequired().HasMaxLength(32);
        builder.Property(p => p.Title).IsRequired().HasMaxLength(120);

        builder.HasIndex(p => p.Code).IsUnique();
        builder.HasIndex(p => p.DepartmentId);

        builder.HasOne(p => p.Department)
            .WithMany(d => d.Positions)
            .HasForeignKey(p => p.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.ToTable("employees");
        builder.ConfigureBaseEntity();

        builder.Property(e => e.PersonnelCode).IsRequired().HasMaxLength(32);
        builder.Property(e => e.FirstName).IsRequired().HasMaxLength(100);
        builder.Property(e => e.LastName).IsRequired().HasMaxLength(100);
        builder.Property(e => e.NationalCode).HasMaxLength(16);
        builder.Property(e => e.MobileNumber).IsRequired().HasMaxLength(20);
        builder.Property(e => e.TerminationReason).HasMaxLength(500);

        builder.HasIndex(e => e.PersonnelCode).IsUnique();
        builder.HasIndex(e => e.UserId).IsUnique();
        builder.HasIndex(e => e.DepartmentId);
        builder.HasIndex(e => e.WorkGroupId);
        builder.HasIndex(e => e.Status);

        builder.HasOne(e => e.User)
            .WithOne(u => u.Employee)
            .HasForeignKey<Employee>(e => e.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Department)
            .WithMany(d => d.Employees)
            .HasForeignKey(e => e.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.WorkGroup)
            .WithMany(w => w.Employees)
            .HasForeignKey(e => e.WorkGroupId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Position)
            .WithMany(p => p.Employees)
            .HasForeignKey(e => e.PositionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class EmployeeStatusHistoryConfiguration : IEntityTypeConfiguration<EmployeeStatusHistory>
{
    public void Configure(EntityTypeBuilder<EmployeeStatusHistory> builder)
    {
        builder.ToTable("employee_status_histories");
        builder.ConfigureBaseEntity();

        builder.Property(h => h.Reason).IsRequired().HasMaxLength(500);
        builder.HasIndex(h => new { h.EmployeeId, h.ChangedAtUtc });

        builder.HasOne(h => h.Employee)
            .WithMany(e => e.StatusHistory)
            .HasForeignKey(h => h.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> builder)
    {
        builder.ToTable("invitations");
        builder.ConfigureBaseEntity();

        builder.Property(i => i.CodeHash).IsRequired().HasMaxLength(128);
        builder.Property(i => i.MobileNumber).IsRequired().HasMaxLength(20);
        builder.Property(i => i.PersonnelCode).HasMaxLength(32);
        builder.Property(i => i.TargetRoleCode).IsRequired().HasMaxLength(64);

        builder.HasIndex(i => i.CodeHash).IsUnique();
        builder.HasIndex(i => i.MobileNumber);
        builder.HasIndex(i => i.ExpiresAtUtc);
    }
}

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("audit_logs");
        builder.HasKey(a => a.Id);

        builder.Property(a => a.ActorUsername).HasMaxLength(64);
        builder.Property(a => a.ActorRolesSnapshot).HasMaxLength(256);
        builder.Property(a => a.ActionType).IsRequired().HasMaxLength(100);
        builder.Property(a => a.EntityName).IsRequired().HasMaxLength(100);
        builder.Property(a => a.RecordId).HasMaxLength(128);
        builder.Property(a => a.OldValuesJson).HasColumnType("jsonb");
        builder.Property(a => a.NewValuesJson).HasColumnType("jsonb");
        builder.Property(a => a.Reason).HasMaxLength(500);
        builder.Property(a => a.RequestId).IsRequired().HasMaxLength(64);
        builder.Property(a => a.CorrelationId).HasMaxLength(64);
        builder.Property(a => a.ClientIpAddress).HasMaxLength(64);
        builder.Property(a => a.UserAgent).HasMaxLength(512);
        builder.Property(a => a.HttpMethod).HasMaxLength(16);
        builder.Property(a => a.RequestPath).HasMaxLength(256);

        builder.HasIndex(a => a.OccurredAtUtc);
        builder.HasIndex(a => new { a.EntityName, a.RecordId });
        builder.HasIndex(a => a.ActorUserId);
        builder.HasIndex(a => a.IsSecurityEvent);
    }
}

public sealed class SystemSettingConfiguration : IEntityTypeConfiguration<SystemSetting>
{
    public void Configure(EntityTypeBuilder<SystemSetting> builder)
    {
        builder.ToTable("system_settings");
        builder.ConfigureBaseEntity();

        builder.Property(s => s.Key).IsRequired().HasMaxLength(128);
        builder.Property(s => s.Value).IsRequired().HasMaxLength(4000);
        builder.Property(s => s.ValueType).IsRequired().HasMaxLength(32);
        builder.Property(s => s.Category).IsRequired().HasMaxLength(64);
        builder.Property(s => s.Description).HasMaxLength(500);

        builder.HasIndex(s => s.Key).IsUnique();
        builder.HasIndex(s => s.Category);
    }
}

public sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("idempotency_records");
        builder.HasKey(r => r.Id);

        builder.Property(r => r.IdempotencyKey).IsRequired().HasMaxLength(128);
        builder.Property(r => r.RequestPath).IsRequired().HasMaxLength(256);
        builder.Property(r => r.RequestHash).IsRequired().HasMaxLength(128);
        builder.Property(r => r.ResponseBodyJson).IsRequired().HasColumnType("text");

        builder.HasIndex(r => new { r.IdempotencyKey, r.RequestPath }).IsUnique();
        builder.HasIndex(r => r.ExpiresAtUtc);
    }
}
