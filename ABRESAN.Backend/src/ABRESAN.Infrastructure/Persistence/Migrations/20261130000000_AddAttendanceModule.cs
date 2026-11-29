using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ABRESAN.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAttendanceModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "attendance_devices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LinkedUserDeviceId = table.Column<Guid>(type: "uuid", nullable: true),
                    DeviceCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Platform = table.Column<int>(type: "integer", nullable: false),
                    LocationLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SupportsFaceRecognition = table.Column<bool>(type: "boolean", nullable: false),
                    SupportsLivenessCheck = table.Column<bool>(type: "boolean", nullable: false),
                    SupportsFingerprint = table.Column<bool>(type: "boolean", nullable: false),
                    BiometricProviderName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    IsAuthorized = table.Column<bool>(type: "boolean", nullable: false),
                    IsRevoked = table.Column<bool>(type: "boolean", nullable: false),
                    RevokedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RevocationReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    LastSeenAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_devices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_attendance_devices_devices_LinkedUserDeviceId",
                        column: x => x.LinkedUserDeviceId,
                        principalTable: "devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "attendance_records",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    AttendanceDateIran = table.Column<DateOnly>(type: "date", nullable: false),
                    CheckInUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CheckOutUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CheckInClaimedDeviceUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CheckOutClaimedDeviceUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    SourceType = table.Column<int>(type: "integer", nullable: false),
                    SyncStatus = table.Column<int>(type: "integer", nullable: false),
                    IsIncompleteFlagged = table.Column<bool>(type: "boolean", nullable: false),
                    IncompleteFlaggedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IncompleteManagerNotifiedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsTemporary = table.Column<bool>(type: "boolean", nullable: false),
                    RegisteredBySupervisorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    TemporaryRegistrationReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TemporaryRegisteredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RequiresManagerApproval = table.Column<bool>(type: "boolean", nullable: false),
                    ApprovedByManagerUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ManagerDecisionAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ManagerDecisionNotes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AssignedShiftId = table.Column<Guid>(type: "uuid", nullable: true),
                    ShiftLinkStatus = table.Column<int>(type: "integer", nullable: false),
                    ShiftEvaluationNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_records", x => x.Id);
                    table.ForeignKey(
                        name: "FK_attendance_records_employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_records_users_ApprovedByManagerUserId",
                        column: x => x.ApprovedByManagerUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_records_users_RegisteredBySupervisorUserId",
                        column: x => x.RegisteredBySupervisorUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "attendance_events",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AttendanceRecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    AttendanceDeviceId = table.Column<Guid>(type: "uuid", nullable: true),
                    EventType = table.Column<int>(type: "integer", nullable: false),
                    SourceType = table.Column<int>(type: "integer", nullable: false),
                    ClientEventId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ServerRecordedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeviceClaimedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NetworkZone = table.Column<int>(type: "integer", nullable: false),
                    ResolvedClientIp = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    IsViaTrustedProxy = table.Column<bool>(type: "boolean", nullable: false),
                    NetworkPolicyReason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    VerificationMethod = table.Column<int>(type: "integer", nullable: false),
                    VerificationOutcome = table.Column<int>(type: "integer", nullable: false),
                    VerificationProvider = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    VerificationConfidenceScore = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: true),
                    VerificationReferenceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    SyncStatus = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_attendance_events_attendance_devices_AttendanceDeviceId",
                        column: x => x.AttendanceDeviceId,
                        principalTable: "attendance_devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_events_attendance_records_AttendanceRecordId",
                        column: x => x.AttendanceRecordId,
                        principalTable: "attendance_records",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_events_employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "attendance_correction_requests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AttendanceRecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    OriginalCheckInUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OriginalCheckOutUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProposedCheckInUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProposedCheckOutUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RequestedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReviewedByManagerUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedByManagerUsername = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ReviewedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ManagerComment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_correction_requests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_attendance_correction_requests_attendance_records_Attendanc~",
                        column: x => x.AttendanceRecordId,
                        principalTable: "attendance_records",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_correction_requests_employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_correction_requests_users_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_correction_requests_users_ReviewedByManagerUserId",
                        column: x => x.ReviewedByManagerUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "attendance_sync_records",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    AttendanceDeviceId = table.Column<Guid>(type: "uuid", nullable: true),
                    AttendanceEventId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClientEventId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    EventType = table.Column<int>(type: "integer", nullable: false),
                    DeviceClaimedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ServerReceivedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SyncStatus = table.Column<int>(type: "integer", nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    LastAttemptAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RejectionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    NetworkZoneAtSync = table.Column<int>(type: "integer", nullable: false),
                    ResolvedClientIpAtSync = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    RequestId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_sync_records", x => x.Id);
                    table.ForeignKey(
                        name: "FK_attendance_sync_records_attendance_devices_AttendanceDevice~",
                        column: x => x.AttendanceDeviceId,
                        principalTable: "attendance_devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_sync_records_attendance_events_AttendanceEventId",
                        column: x => x.AttendanceEventId,
                        principalTable: "attendance_events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_sync_records_employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "attendance_reviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AttendanceRecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    CorrectionRequestId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewType = table.Column<int>(type: "integer", nullable: false),
                    Decision = table.Column<int>(type: "integer", nullable: false),
                    ReviewerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReviewerUsername = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ReviewerRoleSnapshot = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    PreviousStateJson = table.Column<string>(type: "jsonb", nullable: true),
                    NewStateJson = table.Column<string>(type: "jsonb", nullable: true),
                    ReviewedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    NetworkZone = table.Column<int>(type: "integer", nullable: false),
                    ResolvedClientIp = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    RequestId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_reviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_attendance_reviews_attendance_correction_requests_Correctio~",
                        column: x => x.CorrectionRequestId,
                        principalTable: "attendance_correction_requests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_reviews_attendance_records_AttendanceRecordId",
                        column: x => x.AttendanceRecordId,
                        principalTable: "attendance_records",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_attendance_reviews_users_ReviewerUserId",
                        column: x => x.ReviewerUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Indexes
            migrationBuilder.CreateIndex(name: "IX_attendance_devices_DeviceCode", table: "attendance_devices", column: "DeviceCode", unique: true);
            migrationBuilder.CreateIndex(name: "IX_attendance_devices_IsAuthorized", table: "attendance_devices", column: "IsAuthorized");
            migrationBuilder.CreateIndex(name: "IX_attendance_devices_LinkedUserDeviceId", table: "attendance_devices", column: "LinkedUserDeviceId");

            migrationBuilder.CreateIndex(name: "IX_attendance_records_ApprovedByManagerUserId", table: "attendance_records", column: "ApprovedByManagerUserId");
            migrationBuilder.CreateIndex(name: "IX_attendance_records_EmployeeId_AttendanceDateIran", table: "attendance_records", columns: new[] { "EmployeeId", "AttendanceDateIran" });
            migrationBuilder.CreateIndex(
                name: "UX_attendance_records_single_open_per_employee",
                table: "attendance_records",
                column: "EmployeeId",
                unique: true,
                filter: "\"Status\" = 1");
            migrationBuilder.CreateIndex(name: "IX_attendance_records_IsIncompleteFlagged", table: "attendance_records", column: "IsIncompleteFlagged");
            migrationBuilder.CreateIndex(name: "IX_attendance_records_RegisteredBySupervisorUserId", table: "attendance_records", column: "RegisteredBySupervisorUserId");
            migrationBuilder.CreateIndex(name: "IX_attendance_records_RequiresManagerApproval", table: "attendance_records", column: "RequiresManagerApproval");
            migrationBuilder.CreateIndex(name: "IX_attendance_records_Status", table: "attendance_records", column: "Status");

            migrationBuilder.CreateIndex(name: "IX_attendance_events_AttendanceDeviceId", table: "attendance_events", column: "AttendanceDeviceId");
            migrationBuilder.CreateIndex(name: "IX_attendance_events_AttendanceRecordId", table: "attendance_events", column: "AttendanceRecordId");
            migrationBuilder.CreateIndex(name: "IX_attendance_events_EmployeeId_ClientEventId", table: "attendance_events", columns: new[] { "EmployeeId", "ClientEventId" }, unique: true);
            migrationBuilder.CreateIndex(name: "IX_attendance_events_EmployeeId_IdempotencyKey", table: "attendance_events", columns: new[] { "EmployeeId", "IdempotencyKey" }, unique: true);
            migrationBuilder.CreateIndex(name: "IX_attendance_events_ServerRecordedAtUtc", table: "attendance_events", column: "ServerRecordedAtUtc");

            migrationBuilder.CreateIndex(name: "IX_attendance_correction_requests_AttendanceRecordId", table: "attendance_correction_requests", column: "AttendanceRecordId");
            migrationBuilder.CreateIndex(name: "IX_attendance_correction_requests_EmployeeId", table: "attendance_correction_requests", column: "EmployeeId");
            migrationBuilder.CreateIndex(name: "IX_attendance_correction_requests_RequestedByUserId", table: "attendance_correction_requests", column: "RequestedByUserId");
            migrationBuilder.CreateIndex(name: "IX_attendance_correction_requests_ReviewedByManagerUserId", table: "attendance_correction_requests", column: "ReviewedByManagerUserId");
            migrationBuilder.CreateIndex(name: "IX_attendance_correction_requests_Status", table: "attendance_correction_requests", column: "Status");

            migrationBuilder.CreateIndex(name: "IX_attendance_sync_records_AttendanceDeviceId", table: "attendance_sync_records", column: "AttendanceDeviceId");
            migrationBuilder.CreateIndex(name: "IX_attendance_sync_records_AttendanceEventId", table: "attendance_sync_records", column: "AttendanceEventId");
            migrationBuilder.CreateIndex(name: "IX_attendance_sync_records_EmployeeId_ClientEventId", table: "attendance_sync_records", columns: new[] { "EmployeeId", "ClientEventId" }, unique: true);
            migrationBuilder.CreateIndex(name: "IX_attendance_sync_records_SyncStatus", table: "attendance_sync_records", column: "SyncStatus");

            migrationBuilder.CreateIndex(name: "IX_attendance_reviews_AttendanceRecordId", table: "attendance_reviews", column: "AttendanceRecordId");
            migrationBuilder.CreateIndex(name: "IX_attendance_reviews_CorrectionRequestId", table: "attendance_reviews", column: "CorrectionRequestId");
            migrationBuilder.CreateIndex(name: "IX_attendance_reviews_ReviewedAtUtc", table: "attendance_reviews", column: "ReviewedAtUtc");
            migrationBuilder.CreateIndex(name: "IX_attendance_reviews_ReviewerUserId", table: "attendance_reviews", column: "ReviewerUserId");

            // Database-level retention & immutability enforcement for attendance tables
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION prevent_attendance_hard_delete()
                RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'Hard deletion of attendance records is strictly prohibited by ABRESAN retention policy.';
                END;
                $$ LANGUAGE plpgsql;

                CREATE OR REPLACE FUNCTION prevent_attendance_ledger_mutation()
                RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'Attendance event and review ledgers are strictly append-only; UPDATE and DELETE are prohibited.';
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER trg_attendance_records_no_delete
                BEFORE DELETE ON attendance_records
                FOR EACH ROW EXECUTE FUNCTION prevent_attendance_hard_delete();

                CREATE TRIGGER trg_attendance_correction_requests_no_delete
                BEFORE DELETE ON attendance_correction_requests
                FOR EACH ROW EXECUTE FUNCTION prevent_attendance_hard_delete();

                CREATE TRIGGER trg_attendance_sync_records_no_delete
                BEFORE DELETE ON attendance_sync_records
                FOR EACH ROW EXECUTE FUNCTION prevent_attendance_hard_delete();

                CREATE TRIGGER trg_attendance_events_immutable
                BEFORE UPDATE OR DELETE ON attendance_events
                FOR EACH ROW EXECUTE FUNCTION prevent_attendance_ledger_mutation();

                CREATE TRIGGER trg_attendance_reviews_immutable
                BEFORE UPDATE OR DELETE ON attendance_reviews
                FOR EACH ROW EXECUTE FUNCTION prevent_attendance_ledger_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_attendance_reviews_immutable ON attendance_reviews;
                DROP TRIGGER IF EXISTS trg_attendance_events_immutable ON attendance_events;
                DROP TRIGGER IF EXISTS trg_attendance_sync_records_no_delete ON attendance_sync_records;
                DROP TRIGGER IF EXISTS trg_attendance_correction_requests_no_delete ON attendance_correction_requests;
                DROP TRIGGER IF EXISTS trg_attendance_records_no_delete ON attendance_records;
                DROP FUNCTION IF EXISTS prevent_attendance_ledger_mutation();
                DROP FUNCTION IF EXISTS prevent_attendance_hard_delete();
                """);

            migrationBuilder.DropTable(name: "attendance_reviews");
            migrationBuilder.DropTable(name: "attendance_sync_records");
            migrationBuilder.DropTable(name: "attendance_correction_requests");
            migrationBuilder.DropTable(name: "attendance_events");
            migrationBuilder.DropTable(name: "attendance_records");
            migrationBuilder.DropTable(name: "attendance_devices");
        }
    }
}
