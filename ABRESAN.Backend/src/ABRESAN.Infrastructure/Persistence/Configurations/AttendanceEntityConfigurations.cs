using ABRESAN.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ABRESAN.Infrastructure.Persistence.Configurations;

public sealed class AttendanceDeviceConfiguration : IEntityTypeConfiguration<AttendanceDevice>
{
    public void Configure(EntityTypeBuilder<AttendanceDevice> builder)
    {
        builder.ToTable("attendance_devices");
        builder.ConfigureBaseEntity();

        builder.Property(d => d.DeviceCode).IsRequired().HasMaxLength(128);
        builder.Property(d => d.Name).IsRequired().HasMaxLength(160);
        builder.Property(d => d.LocationLabel).HasMaxLength(200);
        builder.Property(d => d.BiometricProviderName).HasMaxLength(120);
        builder.Property(d => d.RevocationReason).HasMaxLength(500);

        builder.HasIndex(d => d.DeviceCode).IsUnique();
        builder.HasIndex(d => d.LinkedUserDeviceId);
        builder.HasIndex(d => d.IsAuthorized);

        builder.HasOne(d => d.LinkedUserDevice)
            .WithMany()
            .HasForeignKey(d => d.LinkedUserDeviceId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AttendanceRecordConfiguration : IEntityTypeConfiguration<AttendanceRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceRecord> builder)
    {
        builder.ToTable("attendance_records");
        builder.ConfigureBaseEntity();

        builder.Property(r => r.AttendanceDateIran).IsRequired();
        builder.Property(r => r.TemporaryRegistrationReason).HasMaxLength(1000);
        builder.Property(r => r.ManagerDecisionNotes).HasMaxLength(1000);
        builder.Property(r => r.ShiftEvaluationNote).IsRequired().HasMaxLength(500);

        builder.HasIndex(r => new { r.EmployeeId, r.AttendanceDateIran });
        builder.HasIndex(r => r.EmployeeId)
            .HasDatabaseName("UX_attendance_records_single_open_per_employee")
            .IsUnique()
            .HasFilter("\"Status\" = 1");
        builder.HasIndex(r => r.Status);
        builder.HasIndex(r => r.IsIncompleteFlagged);
        builder.HasIndex(r => r.RequiresManagerApproval);
        builder.HasIndex(r => r.RegisteredBySupervisorUserId);
        builder.HasIndex(r => r.ApprovedByManagerUserId);

        builder.HasOne(r => r.Employee)
            .WithMany()
            .HasForeignKey(r => r.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.RegisteredBySupervisorUser)
            .WithMany()
            .HasForeignKey(r => r.RegisteredBySupervisorUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.ApprovedByManagerUser)
            .WithMany()
            .HasForeignKey(r => r.ApprovedByManagerUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AttendanceEventConfiguration : IEntityTypeConfiguration<AttendanceEvent>
{
    public void Configure(EntityTypeBuilder<AttendanceEvent> builder)
    {
        builder.ToTable("attendance_events");
        builder.ConfigureBaseEntity();

        builder.Property(e => e.ClientEventId).IsRequired().HasMaxLength(128);
        builder.Property(e => e.IdempotencyKey).IsRequired().HasMaxLength(128);
        builder.Property(e => e.ServerRecordedAtUtc).IsRequired();
        builder.Property(e => e.ResolvedClientIp).HasMaxLength(64);
        builder.Property(e => e.NetworkPolicyReason).IsRequired().HasMaxLength(100);
        builder.Property(e => e.VerificationProvider).HasMaxLength(120);
        builder.Property(e => e.VerificationConfidenceScore).HasPrecision(5, 4);
        builder.Property(e => e.VerificationReferenceId).HasMaxLength(128);
        builder.Property(e => e.RequestId).IsRequired().HasMaxLength(64);
        builder.Property(e => e.Notes).HasMaxLength(500);

        builder.HasIndex(e => new { e.EmployeeId, e.ClientEventId }).IsUnique();
        builder.HasIndex(e => new { e.EmployeeId, e.IdempotencyKey }).IsUnique();
        builder.HasIndex(e => e.AttendanceRecordId);
        builder.HasIndex(e => e.AttendanceDeviceId);
        builder.HasIndex(e => e.ServerRecordedAtUtc);

        builder.HasOne(e => e.AttendanceRecord)
            .WithMany(r => r.Events)
            .HasForeignKey(e => e.AttendanceRecordId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Employee)
            .WithMany()
            .HasForeignKey(e => e.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.AttendanceDevice)
            .WithMany()
            .HasForeignKey(e => e.AttendanceDeviceId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AttendanceSyncRecordConfiguration : IEntityTypeConfiguration<AttendanceSyncRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceSyncRecord> builder)
    {
        builder.ToTable("attendance_sync_records");
        builder.ConfigureBaseEntity();

        builder.Property(s => s.ClientEventId).IsRequired().HasMaxLength(128);
        builder.Property(s => s.IdempotencyKey).IsRequired().HasMaxLength(128);
        builder.Property(s => s.DeviceClaimedAtUtc).IsRequired();
        builder.Property(s => s.ServerReceivedAtUtc).IsRequired();
        builder.Property(s => s.LastAttemptAtUtc).IsRequired();
        builder.Property(s => s.RejectionReason).HasMaxLength(500);
        builder.Property(s => s.ResolvedClientIpAtSync).HasMaxLength(64);
        builder.Property(s => s.RequestId).IsRequired().HasMaxLength(64);

        builder.HasIndex(s => new { s.EmployeeId, s.ClientEventId }).IsUnique();
        builder.HasIndex(s => s.AttendanceDeviceId);
        builder.HasIndex(s => s.AttendanceEventId);
        builder.HasIndex(s => s.SyncStatus);

        builder.HasOne(s => s.Employee)
            .WithMany()
            .HasForeignKey(s => s.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(s => s.AttendanceDevice)
            .WithMany()
            .HasForeignKey(s => s.AttendanceDeviceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(s => s.AttendanceEvent)
            .WithMany()
            .HasForeignKey(s => s.AttendanceEventId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AttendanceCorrectionRequestConfiguration : IEntityTypeConfiguration<AttendanceCorrectionRequest>
{
    public void Configure(EntityTypeBuilder<AttendanceCorrectionRequest> builder)
    {
        builder.ToTable("attendance_correction_requests");
        builder.ConfigureBaseEntity();

        builder.Property(c => c.Reason).IsRequired().HasMaxLength(1000);
        builder.Property(c => c.RequestedAtUtc).IsRequired();
        builder.Property(c => c.ReviewedByManagerUsername).HasMaxLength(64);
        builder.Property(c => c.ManagerComment).HasMaxLength(1000);

        builder.HasIndex(c => c.AttendanceRecordId);
        builder.HasIndex(c => c.EmployeeId);
        builder.HasIndex(c => c.RequestedByUserId);
        builder.HasIndex(c => c.ReviewedByManagerUserId);
        builder.HasIndex(c => c.Status);

        builder.HasOne(c => c.AttendanceRecord)
            .WithMany(r => r.CorrectionRequests)
            .HasForeignKey(c => c.AttendanceRecordId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(c => c.Employee)
            .WithMany()
            .HasForeignKey(c => c.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(c => c.RequestedByUser)
            .WithMany()
            .HasForeignKey(c => c.RequestedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(c => c.ReviewedByManagerUser)
            .WithMany()
            .HasForeignKey(c => c.ReviewedByManagerUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AttendanceReviewConfiguration : IEntityTypeConfiguration<AttendanceReview>
{
    public void Configure(EntityTypeBuilder<AttendanceReview> builder)
    {
        builder.ToTable("attendance_reviews");
        builder.ConfigureBaseEntity();

        builder.Property(rv => rv.ReviewerUsername).IsRequired().HasMaxLength(64);
        builder.Property(rv => rv.ReviewerRoleSnapshot).IsRequired().HasMaxLength(256);
        builder.Property(rv => rv.Notes).IsRequired().HasMaxLength(1000);
        builder.Property(rv => rv.PreviousStateJson).HasColumnType("jsonb");
        builder.Property(rv => rv.NewStateJson).HasColumnType("jsonb");
        builder.Property(rv => rv.ReviewedAtUtc).IsRequired();
        builder.Property(rv => rv.ResolvedClientIp).HasMaxLength(64);
        builder.Property(rv => rv.RequestId).IsRequired().HasMaxLength(64);

        builder.HasIndex(rv => rv.AttendanceRecordId);
        builder.HasIndex(rv => rv.CorrectionRequestId);
        builder.HasIndex(rv => rv.ReviewerUserId);
        builder.HasIndex(rv => rv.ReviewedAtUtc);

        builder.HasOne(rv => rv.AttendanceRecord)
            .WithMany(r => r.Reviews)
            .HasForeignKey(rv => rv.AttendanceRecordId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(rv => rv.CorrectionRequest)
            .WithMany()
            .HasForeignKey(rv => rv.CorrectionRequestId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(rv => rv.ReviewerUser)
            .WithMany()
            .HasForeignKey(rv => rv.ReviewerUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
