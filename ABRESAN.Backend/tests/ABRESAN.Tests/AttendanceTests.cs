using System.Net;
using System.Net.Http.Json;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Enums;
using ABRESAN.Infrastructure.Persistence;
using ABRESAN.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ABRESAN.Tests;

public sealed class AttendanceTests : IAsyncLifetime
{
    private readonly AbresanTestFactory _factory = new();

    public Task InitializeAsync() => _factory.InitializeAsync();
    public Task DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task CheckIn_And_CheckOut_ShouldUseServerTime_PreventDuplicates_SupportIdempotency_AndWriteAuditLogs()
    {
        var anonClient = _factory.CreateClient();
        var gm = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.att1", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken);

        var dept = await CreateDepartmentAsync(gmClient, "ATT-D1", "سالن تولید یک");
        var emp = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.punch1", "09123001001", SystemRoles.Employee, dept.Id);
        var empClient = AbresanTestFactory.WithRemoteIp(
            AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken),
            "192.168.50.10");

        // 1. Check-In succeeds from Factory LAN
        var checkInTime = _factory.Clock.UtcNow;
        var checkInResp = await empClient.PostAsJsonAsync("/api/v1/attendance/check-in",
            new AttendancePunchRequest("idem-checkin-0001", "evt-checkin-0001"));
        Assert.Equal(HttpStatusCode.Created, checkInResp.StatusCode);

        var checkIn = (await checkInResp.Content.ReadFromJsonAsync<AttendancePunchResponse>())!;
        Assert.Equal(AttendanceEventType.CheckIn, checkIn.EventType);
        Assert.Equal(AttendanceRecordStatus.Open, checkIn.RecordStatus);
        Assert.Equal(NetworkZone.FactoryInternalNetwork, checkIn.NetworkZone);
        Assert.Equal(ShiftLinkStatus.Unassigned, checkIn.ShiftLinkStatus);
        Assert.Equal(checkInTime, checkIn.ServerRecordedAtUtc);
        Assert.False(checkIn.IsDuplicateReplay);

        // 2. Replaying the exact same IdempotencyKey safely returns the same record without creating a duplicate
        var replayResp = await empClient.PostAsJsonAsync("/api/v1/attendance/check-in",
            new AttendancePunchRequest("idem-checkin-0001", "evt-checkin-0001"));
        Assert.Equal(HttpStatusCode.OK, replayResp.StatusCode);
        var replay = (await replayResp.Content.ReadFromJsonAsync<AttendancePunchResponse>())!;
        Assert.True(replay.IsDuplicateReplay);
        Assert.Equal(checkIn.AttendanceRecordId, replay.AttendanceRecordId);
        Assert.Equal(checkIn.AttendanceEventId, replay.AttendanceEventId);

        // 3. Duplicate check-in with a NEW key while open MUST be rejected (409 Conflict)
        _factory.Clock.Advance(TimeSpan.FromMinutes(10));
        var dupCheckInResp = await empClient.PostAsJsonAsync("/api/v1/attendance/check-in",
            new AttendancePunchRequest("idem-checkin-0002", "evt-checkin-0002"));
        Assert.Equal(HttpStatusCode.Conflict, dupCheckInResp.StatusCode);

        // 4. Check-Out succeeds after working interval
        _factory.Clock.Advance(TimeSpan.FromHours(8));
        var checkOutTime = _factory.Clock.UtcNow;
        var checkOutResp = await empClient.PostAsJsonAsync("/api/v1/attendance/check-out",
            new AttendancePunchRequest("idem-checkout-0001", "evt-checkout-0001"));
        Assert.Equal(HttpStatusCode.OK, checkOutResp.StatusCode);

        var checkOut = (await checkOutResp.Content.ReadFromJsonAsync<AttendancePunchResponse>())!;
        Assert.Equal(AttendanceEventType.CheckOut, checkOut.EventType);
        Assert.Equal(AttendanceRecordStatus.Completed, checkOut.RecordStatus);
        Assert.Equal(checkIn.AttendanceRecordId, checkOut.AttendanceRecordId);
        Assert.Equal(checkOutTime, checkOut.ServerRecordedAtUtc);

        // 5. Duplicate check-out with a new key MUST be rejected (409 Conflict)
        _factory.Clock.Advance(TimeSpan.FromMinutes(5));
        var dupCheckOutResp = await empClient.PostAsJsonAsync("/api/v1/attendance/check-out",
            new AttendancePunchRequest("idem-checkout-0002", "evt-checkout-0002"));
        Assert.Equal(HttpStatusCode.Conflict, dupCheckOutResp.StatusCode);

        // 6. Verify AuditLogs recorded both check-in and check-out
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();
        var auditActions = await db.AuditLogs
            .AsNoTracking()
            .Where(a => a.RecordId == checkIn.AttendanceRecordId.ToString())
            .Select(a => a.ActionType)
            .ToListAsync();

        Assert.Contains("ATTENDANCE_CHECK_IN", auditActions);
        Assert.Contains("ATTENDANCE_CHECK_OUT", auditActions);
    }

    [Fact]
    public async Task NetworkPolicy_ShouldRejectUnauthorizedAndSpoofedIps_AndAllowFactoryLanAndManagerVpn()
    {
        var anonClient = _factory.CreateClient();
        var gm = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.net1", "StrongPass#2026!");
        var gmFactoryClient = AbresanTestFactory.WithRemoteIp(
            AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken),
            "192.168.50.2");

        var dept = await CreateDepartmentAsync(gmFactoryClient, "NET-D1", "واحد شبکه");
        var emp = await InviteRegisterAndLoginAsync(gmFactoryClient, anonClient, "emp.net1", "09123001002", SystemRoles.Employee, dept.Id);

        // 1. Public IP with spoofed X-Forwarded-For claiming Factory LAN MUST be rejected (403 Forbidden)
        var spoofedClient = AbresanTestFactory.WithRemoteIp(
            AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken),
            "203.0.113.45");
        spoofedClient.DefaultRequestHeaders.Add("X-Forwarded-For", "192.168.50.99");

        var deniedResp = await spoofedClient.PostAsJsonAsync("/api/v1/attendance/check-in",
            new AttendancePunchRequest("idem-spoofed-0001"));
        Assert.Equal(HttpStatusCode.Forbidden, deniedResp.StatusCode);

        // 2. Manager VPN IP CANNOT be used for standard employee check-in (403 Forbidden)
        var vpnEmpClient = AbresanTestFactory.WithRemoteIp(
            AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken),
            "172.20.1.14");
        var vpnCheckInResp = await vpnEmpClient.PostAsJsonAsync("/api/v1/attendance/check-in",
            new AttendancePunchRequest("idem-vpn-emp-0001"));
        Assert.Equal(HttpStatusCode.Forbidden, vpnCheckInResp.StatusCode);

        // 3. Authorized Factory LAN check-in succeeds
        var lanEmpClient = AbresanTestFactory.WithRemoteIp(
            AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken),
            "192.168.50.25");
        var okPunchResp = await lanEmpClient.PostAsJsonAsync("/api/v1/attendance/check-in",
            new AttendancePunchRequest("idem-lan-ok-0001"));
        Assert.Equal(HttpStatusCode.Created, okPunchResp.StatusCode);
        var punch = (await okPunchResp.Content.ReadFromJsonAsync<AttendancePunchResponse>())!;

        // 4. Employee submits correction; GM approves remotely via trusted Manager VPN (172.20.1.14 -> 200 OK)
        //    while GM from untrusted public IP (203.0.113.88) is blocked (403 Forbidden)
        var corrResp = await lanEmpClient.PostAsJsonAsync("/api/v1/attendance/corrections",
            new CreateAttendanceCorrectionRequest(punch.AttendanceRecordId, punch.ServerRecordedAtUtc.AddMinutes(-5), null, "خطای ساعت ورود"));
        Assert.Equal(HttpStatusCode.Created, corrResp.StatusCode);
        var correction = (await corrResp.Content.ReadFromJsonAsync<AttendanceCorrectionRequestDto>())!;

        var gmPublicClient = AbresanTestFactory.WithRemoteIp(
            AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken),
            "203.0.113.88");
        var gmPublicDeny = await gmPublicClient.PostAsJsonAsync(
            $"/api/v1/attendance/corrections/{correction.Id}/review",
            new AttendanceDecisionRequest(true, "تلاش از اینترنت عمومی"));
        Assert.Equal(HttpStatusCode.Forbidden, gmPublicDeny.StatusCode);

        var gmVpnClient = AbresanTestFactory.WithRemoteIp(
            AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken),
            "172.20.1.14");
        var gmVpnApprove = await gmVpnClient.PostAsJsonAsync(
            $"/api/v1/attendance/corrections/{correction.Id}/review",
            new AttendanceDecisionRequest(true, "تأیید از طریق VPN مجاز مدیران"));
        Assert.Equal(HttpStatusCode.OK, gmVpnApprove.StatusCode);

        // Confirm security denial audit log was recorded
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();
        Assert.True(await db.AuditLogs.AnyAsync(a => a.ActionType == "ATTENDANCE_NETWORK_DENIED" && a.IsSecurityEvent));
        Assert.True(await db.AuditLogs.AnyAsync(a => a.ActionType == "ATTENDANCE_MANAGER_NETWORK_DENIED" && a.IsSecurityEvent));
    }

    [Fact]
    public async Task EmployeeAndSupervisor_DataIsolation_ShouldBlockCrossEmployeeAndCrossUnitAccess()
    {
        var anonClient = _factory.CreateClient();
        var gm = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.iso1", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken);

        var deptA = await CreateDepartmentAsync(gmClient, "ISO-A", "واحد الف");
        var deptB = await CreateDepartmentAsync(gmClient, "ISO-B", "واحد ب");

        var empA = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.iso.a", "09123001011", SystemRoles.Employee, deptA.Id);
        var empB = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.iso.b", "09123001012", SystemRoles.Employee, deptB.Id);
        var supA = await InviteRegisterAndLoginAsync(gmClient, anonClient, "sup.iso.a", "09123001013", SystemRoles.Supervisor, deptA.Id);

        var empAClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), empA.AccessToken), "192.168.50.31");
        var empBClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), empB.AccessToken), "192.168.50.32");
        var supAClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), supA.AccessToken), "192.168.50.33");

        var punchA = (await (await empAClient.PostAsJsonAsync("/api/v1/attendance/check-in", new AttendancePunchRequest("idem-iso-a-0001"))).Content.ReadFromJsonAsync<AttendancePunchResponse>())!;
        var punchB = (await (await empBClient.PostAsJsonAsync("/api/v1/attendance/check-in", new AttendancePunchRequest("idem-iso-b-0001"))).Content.ReadFromJsonAsync<AttendancePunchResponse>())!;

        // 1. Employee A CANNOT view Employee B's record detail, query Employee B's list, or submit correction on Employee B's record
        Assert.Equal(HttpStatusCode.OK, (await empAClient.GetAsync($"/api/v1/attendance/{punchA.AttendanceRecordId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await empAClient.GetAsync($"/api/v1/attendance/{punchB.AttendanceRecordId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await empAClient.GetAsync($"/api/v1/attendance?employeeId={empB.User.EmployeeId}")).StatusCode);

        var crossCorrectionResp = await empAClient.PostAsJsonAsync("/api/v1/attendance/corrections",
            new CreateAttendanceCorrectionRequest(punchB.AttendanceRecordId, punchB.ServerRecordedAtUtc.AddMinutes(-10), null, "تلاش غیرمجاز روی رکورد همکار"));
        Assert.Equal(HttpStatusCode.Forbidden, crossCorrectionResp.StatusCode);

        // 2. Supervisor A CAN view Employee A (same unit) and CANNOT view Employee B (other unit)
        Assert.Equal(HttpStatusCode.OK, (await supAClient.GetAsync($"/api/v1/attendance/{punchA.AttendanceRecordId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await supAClient.GetAsync($"/api/v1/attendance/{punchB.AttendanceRecordId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await supAClient.GetAsync($"/api/v1/attendance?employeeId={empB.User.EmployeeId}")).StatusCode);

        var supList = (await (await supAClient.GetAsync("/api/v1/attendance?page=1&pageSize=50")).Content.ReadFromJsonAsync<PagedResult<AttendanceRecordSummaryDto>>())!;
        Assert.Contains(supList.Items, r => r.Id == punchA.AttendanceRecordId);
        Assert.DoesNotContain(supList.Items, r => r.Id == punchB.AttendanceRecordId);
    }

    [Fact]
    public async Task OfflineEventSync_ShouldSeparateClaimedAndServerTime_AndDeduplicateReplayedEvents()
    {
        var anonClient = _factory.CreateClient();
        var gm = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.sync1", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken);

        var dept = await CreateDepartmentAsync(gmClient, "SYNC-D1", "واحد آفلاین");
        var emp = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.sync1", "09123001021", SystemRoles.Employee, dept.Id);
        var empClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken), "192.168.50.41");

        var serverNow = _factory.Clock.UtcNow;
        var claimedIn = serverNow.AddHours(-3);
        var claimedOut = serverNow.AddHours(-1);

        var batch = new OfflineAttendanceSyncRequest(
        [
            new OfflineAttendanceEventItem("offline-evt-in-001", "offline-idem-in-001", AttendanceEventType.CheckIn, claimedIn),
            new OfflineAttendanceEventItem("offline-evt-out-001", "offline-idem-out-001", AttendanceEventType.CheckOut, claimedOut)
        ]);

        // First sync: both events accepted, device claimed time preserved separately from authoritative server receipt time
        var firstResp = await empClient.PostAsJsonAsync("/api/v1/attendance/offline-sync", batch);
        Assert.Equal(HttpStatusCode.OK, firstResp.StatusCode);
        var first = (await firstResp.Content.ReadFromJsonAsync<OfflineAttendanceSyncResponse>())!;

        Assert.Equal(2, first.TotalReceived);
        Assert.Equal(2, first.SyncedCount);
        Assert.Equal(0, first.DuplicateIgnoredCount);
        Assert.Equal(0, first.RejectedCount);
        Assert.All(first.Results, r =>
        {
            Assert.Equal(AttendanceSyncStatus.SyncedFromOffline, r.SyncStatus);
            Assert.NotEqual(r.DeviceClaimedAtUtc, r.ServerReceivedAtUtc);
            Assert.Equal(serverNow, r.ServerReceivedAtUtc);
        });

        // Replaying the EXACT same offline batch MUST deduplicate without creating duplicate events or records
        _factory.Clock.Advance(TimeSpan.FromMinutes(2));
        var secondResp = await empClient.PostAsJsonAsync("/api/v1/attendance/offline-sync", batch);
        Assert.Equal(HttpStatusCode.OK, secondResp.StatusCode);
        var second = (await secondResp.Content.ReadFromJsonAsync<OfflineAttendanceSyncResponse>())!;

        Assert.Equal(0, second.SyncedCount);
        Assert.Equal(2, second.DuplicateIgnoredCount);
        Assert.All(second.Results, r =>
        {
            Assert.True(r.IsDuplicate);
            Assert.Equal(AttendanceSyncStatus.DuplicateIgnored, r.SyncStatus);
            Assert.Equal(2, r.AttemptCount);
        });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();
        Assert.Equal(1, await db.AttendanceRecords.CountAsync(r => r.EmployeeId == emp.User.EmployeeId));
        Assert.Equal(2, await db.AttendanceEvents.CountAsync(e => e.EmployeeId == emp.User.EmployeeId));
    }

    [Fact]
    public async Task CorrectionRequest_And_SingleGeneralManagerApproval_ShouldUpdateRecordAndLogCompleteAuditTrail()
    {
        var anonClient = _factory.CreateClient();

        // Bootstrap TWO General Managers to verify that ANY ONE of the up-to-3 GMs suffices for approval
        using var bootReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/bootstrap/general-managers");
        bootReq.Headers.Add("X-Bootstrap-Secret", _factory.TestBootstrapSecret);
        bootReq.Content = JsonContent.Create(new BootstrapGeneralManagersRequest(
        [
            new BootstrapGeneralManagerInput("gm.corr.one", "09123002001", "gm1@abresan.local", "StrongPass#2026!", "مدیر", "یک", null),
            new BootstrapGeneralManagerInput("gm.corr.two", "09123002002", "gm2@abresan.local", "StrongPass#2026!", "مدیر", "دو", null)
        ]));
        (await anonClient.SendAsync(bootReq)).EnsureSuccessStatusCode();

        var gm1Login = (await (await anonClient.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("gm.corr.one", "StrongPass#2026!", "dev-gm1", "Test"))).Content.ReadFromJsonAsync<LoginResponse>())!;
        var gm2Login = (await (await anonClient.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("gm.corr.two", "StrongPass#2026!", "dev-gm2", "Test"))).Content.ReadFromJsonAsync<LoginResponse>())!;

        var gm1Client = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), gm1Login.AccessToken), "192.168.50.5");
        var gm2Client = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), gm2Login.AccessToken), "172.20.2.5");

        var dept = await CreateDepartmentAsync(gm1Client, "CORR-D1", "واحد اصلاح");
        var emp = await InviteRegisterAndLoginAsync(gm1Client, anonClient, "emp.corr1", "09123002011", SystemRoles.Employee, dept.Id);
        var empClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken), "192.168.50.51");

        var checkIn = (await (await empClient.PostAsJsonAsync("/api/v1/attendance/check-in", new AttendancePunchRequest("idem-corr-in-001"))).Content.ReadFromJsonAsync<AttendancePunchResponse>())!;
        _factory.Clock.Advance(TimeSpan.FromHours(7));
        await empClient.PostAsJsonAsync("/api/v1/attendance/check-out", new AttendancePunchRequest("idem-corr-out-001"));

        var proposedCheckIn = checkIn.ServerRecordedAtUtc.AddMinutes(-20);
        var createCorrResp = await empClient.PostAsJsonAsync("/api/v1/attendance/corrections",
            new CreateAttendanceCorrectionRequest(checkIn.AttendanceRecordId, proposedCheckIn, null, "تاخیر در اتصال گوشی به وای‌فای سالن"));
        Assert.Equal(HttpStatusCode.Created, createCorrResp.StatusCode);
        var correction = (await createCorrResp.Content.ReadFromJsonAsync<AttendanceCorrectionRequestDto>())!;
        Assert.Equal(AttendanceCorrectionStatus.Pending, correction.Status);

        // Employee CANNOT approve their own correction request (403 Forbidden)
        var selfApproveResp = await empClient.PostAsJsonAsync($"/api/v1/attendance/corrections/{correction.Id}/review",
            new AttendanceDecisionRequest(true, "تلاش غیرمجاز"));
        Assert.Equal(HttpStatusCode.Forbidden, selfApproveResp.StatusCode);

        // GM #2 alone approves the correction via Manager VPN
        var approveResp = await gm2Client.PostAsJsonAsync($"/api/v1/attendance/corrections/{correction.Id}/review",
            new AttendanceDecisionRequest(true, "پس از بررسی گزارش نگهبانی تأیید شد"));
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);
        var approved = (await approveResp.Content.ReadFromJsonAsync<AttendanceCorrectionRequestDto>())!;
        Assert.Equal(AttendanceCorrectionStatus.Approved, approved.Status);
        Assert.Equal("gm.corr.two", approved.ReviewedByManagerUsername);

        // Second review attempt by GM #1 MUST fail with 409 Conflict
        var secondReview = await gm1Client.PostAsJsonAsync($"/api/v1/attendance/corrections/{correction.Id}/review",
            new AttendanceDecisionRequest(false, "تصمیم تکراری"));
        Assert.Equal(HttpStatusCode.Conflict, secondReview.StatusCode);

        // Record detail reflects corrected check-in time, Corrected status, and immutable AttendanceReview
        var detail = (await (await empClient.GetAsync($"/api/v1/attendance/{checkIn.AttendanceRecordId}")).Content.ReadFromJsonAsync<AttendanceRecordDetailDto>())!;
        Assert.Equal(AttendanceRecordStatus.Corrected, detail.Status);
        Assert.Equal(proposedCheckIn, detail.CheckInUtc);
        Assert.Single(detail.Reviews);
        Assert.Equal(AttendanceReviewDecision.Approved, detail.Reviews[0].Decision);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();
        var audit = await db.AuditLogs.AsNoTracking()
            .FirstOrDefaultAsync(a => a.ActionType == "ATTENDANCE_CORRECTION_APPROVED" && a.RecordId == checkIn.AttendanceRecordId.ToString());
        Assert.NotNull(audit);
        Assert.NotNull(audit!.OldValuesJson);
        Assert.NotNull(audit.NewValuesJson);
        Assert.Contains("نگهبانی", audit.Reason);
    }

    [Fact]
    public async Task SupervisorTemporaryRegistration_ShouldEnforceUnitScope_AndRequireGeneralManagerApproval()
    {
        var anonClient = _factory.CreateClient();
        var gm = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.temp1", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken), "192.168.50.6");

        var deptA = await CreateDepartmentAsync(gmClient, "TMP-A", "خط تولید الف");
        var deptB = await CreateDepartmentAsync(gmClient, "TMP-B", "خط تولید ب");

        var empA = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.tmp.a", "09123003001", SystemRoles.Employee, deptA.Id);
        var empB = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.tmp.b", "09123003002", SystemRoles.Employee, deptB.Id);
        var supA = await InviteRegisterAndLoginAsync(gmClient, anonClient, "sup.tmp.a", "09123003003", SystemRoles.Supervisor, deptA.Id);

        var supAClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), supA.AccessToken), "192.168.50.61");

        // 1. Supervisor A CANNOT register temporary attendance for Employee B in Dept B (403 Forbidden)
        var outOfUnitResp = await supAClient.PostAsJsonAsync("/api/v1/attendance/temporary",
            new SupervisorTemporaryAttendanceRequest(empB.User.EmployeeId!.Value, _factory.Clock.UtcNow.AddHours(-1), null, "تلاش خارج از واحد"));
        Assert.Equal(HttpStatusCode.Forbidden, outOfUnitResp.StatusCode);

        // 2. Supervisor A CAN register temporary attendance for Employee A in Dept A -> Status is PendingManagerApproval
        var tempIn = _factory.Clock.UtcNow.AddHours(-2);
        var tempOut = _factory.Clock.UtcNow;
        var createTempResp = await supAClient.PostAsJsonAsync("/api/v1/attendance/temporary",
            new SupervisorTemporaryAttendanceRequest(empA.User.EmployeeId!.Value, tempIn, tempOut, "خرابی گوشی کارمند در شیفت صبح", "temp-idem-0001"));
        Assert.Equal(HttpStatusCode.Created, createTempResp.StatusCode);

        var tempRecord = (await createTempResp.Content.ReadFromJsonAsync<AttendanceRecordDetailDto>())!;
        Assert.True(tempRecord.IsTemporary);
        Assert.True(tempRecord.RequiresManagerApproval);
        Assert.Equal(AttendanceRecordStatus.PendingManagerApproval, tempRecord.Status);
        Assert.Equal(supA.User.UserId, tempRecord.RegisteredBySupervisorUserId);

        // 3. Supervisor CANNOT approve their own temporary entry (403 Forbidden)
        var supSelfApprove = await supAClient.PostAsJsonAsync($"/api/v1/attendance/temporary/{tempRecord.Id}/review",
            new AttendanceDecisionRequest(true, "تلاش غیرمجاز سرپرست"));
        Assert.Equal(HttpStatusCode.Forbidden, supSelfApprove.StatusCode);

        // 4. General Manager approves -> finalized to Completed
        var approveResp = await gmClient.PostAsJsonAsync($"/api/v1/attendance/temporary/{tempRecord.Id}/review",
            new AttendanceDecisionRequest(true, "تردد موقت اضطراری تأیید شد"));
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);

        var finalized = (await approveResp.Content.ReadFromJsonAsync<AttendanceRecordDetailDto>())!;
        Assert.Equal(AttendanceRecordStatus.Completed, finalized.Status);
        Assert.False(finalized.RequiresManagerApproval);
        Assert.Single(finalized.Reviews);
    }

    [Fact]
    public async Task AttendanceRecords_And_Ledgers_ShouldBlockDirectMutationAndHardDeletion()
    {
        var anonClient = _factory.CreateClient();
        var gm = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.immut1", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken), "192.168.50.7");

        var dept = await CreateDepartmentAsync(gmClient, "IMM-D1", "واحد حفاظت داده");
        var emp = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.immut1", "09123004001", SystemRoles.Employee, dept.Id);
        var empClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken), "192.168.50.71");

        var punch = (await (await empClient.PostAsJsonAsync("/api/v1/attendance/check-in", new AttendancePunchRequest("idem-immut-001"))).Content.ReadFromJsonAsync<AttendancePunchResponse>())!;

        // 1. Direct HTTP PUT, PATCH, and DELETE on attendance records MUST NOT exist (405 MethodNotAllowed)
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await gmClient.DeleteAsync($"/api/v1/attendance/{punch.AttendanceRecordId}")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await gmClient.PutAsJsonAsync($"/api/v1/attendance/{punch.AttendanceRecordId}", new { })).StatusCode);

        // 2. DbContext AND PostgreSQL triggers MUST block hard-deletion of AttendanceRecord and mutation/deletion of AttendanceEvent
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();

        var record = await db.AttendanceRecords.SingleAsync(r => r.Id == punch.AttendanceRecordId);
        db.AttendanceRecords.Remove(record);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.Entry(record).State = EntityState.Unchanged;

        var ev = await db.AttendanceEvents.SingleAsync(e => e.Id == punch.AttendanceEventId);
        ev.Notes = "Tampered";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.Entry(ev).State = EntityState.Unchanged;

        await Assert.ThrowsAnyAsync<Exception>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM attendance_records WHERE \"Id\" = {record.Id}"));
        await Assert.ThrowsAnyAsync<Exception>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"UPDATE attendance_events SET \"Notes\" = 'SQL_TAMPER' WHERE \"Id\" = {ev.Id}"));
        await Assert.ThrowsAnyAsync<Exception>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM attendance_events WHERE \"Id\" = {ev.Id}"));
    }

    [Fact]
    public async Task IncompleteAttendance_ShouldFlagOverdueOpenRecordWithoutAutoComplete_AndAllowManagerResolution()
    {
        var anonClient = _factory.CreateClient();
        var gm = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.inc1", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken), "192.168.50.8");

        var dept = await CreateDepartmentAsync(gmClient, "INC-D1", "واحد تردد ناقص");
        var emp = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.inc1", "09123005001", SystemRoles.Employee, dept.Id);
        var empClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken), "192.168.50.81");

        var punch = (await (await empClient.PostAsJsonAsync("/api/v1/attendance/check-in", new AttendancePunchRequest("idem-inc-001"))).Content.ReadFromJsonAsync<AttendancePunchResponse>())!;

        // Advance server clock by 20 hours (exceeds 16h IncompleteThresholdHours) without check-out
        _factory.Clock.Advance(TimeSpan.FromHours(20));

        // Query incomplete list as General Manager -> auto-flags as Incomplete with CheckOutUtc STILL NULL
        var incompleteResp = await gmClient.GetAsync("/api/v1/attendance/incomplete?page=1&pageSize=20");
        Assert.Equal(HttpStatusCode.OK, incompleteResp.StatusCode);
        var incompleteList = (await incompleteResp.Content.ReadFromJsonAsync<PagedResult<AttendanceRecordSummaryDto>>())!;

        var flagged = Assert.Single(incompleteList.Items, r => r.Id == punch.AttendanceRecordId);
        Assert.Equal(AttendanceRecordStatus.Incomplete, flagged.Status);
        Assert.True(flagged.IsIncompleteFlagged);
        Assert.Null(flagged.CheckOutUtc); // NEVER auto-completed!

        // General Manager resolves the incomplete attendance with verified checkout time
        var verifiedCheckout = punch.ServerRecordedAtUtc.AddHours(8);
        var resolveResp = await gmClient.PostAsJsonAsync($"/api/v1/attendance/{punch.AttendanceRecordId}/resolve-incomplete",
            new ResolveIncompleteAttendanceRequest(verifiedCheckout, "بر اساس گزارش خروج نگهبانی ساعت خروج ثبت شد"));
        Assert.Equal(HttpStatusCode.OK, resolveResp.StatusCode);

        var resolved = (await resolveResp.Content.ReadFromJsonAsync<AttendanceRecordDetailDto>())!;
        Assert.Equal(AttendanceRecordStatus.Corrected, resolved.Status);
        Assert.Equal(verifiedCheckout, resolved.CheckOutUtc);
        Assert.False(resolved.IsIncompleteFlagged);
        Assert.Single(resolved.Reviews);
        Assert.Equal(AttendanceReviewType.IncompleteRecordResolution, resolved.Reviews[0].ReviewType);
    }

    [Fact]
    public async Task BiometricVerification_ShouldReportUnavailableHonestly_AndDeviceRegistrationShouldWork()
    {
        var anonClient = _factory.CreateClient();
        var gm = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.bio1", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken), "192.168.50.9");

        // Register future-ready terminal metadata (no raw biometrics stored)
        var devResp = await gmClient.PostAsJsonAsync("/api/v1/attendance/devices",
            new RegisterAttendanceDeviceRequest("KIOSK-GATE-01", "ترمینال ورودی اصلی", AttendanceDeviceKind.FactoryKioskTerminal, DevicePlatform.Android, "درب ورودی ۱", true, true, false, null));
        Assert.Equal(HttpStatusCode.Created, devResp.StatusCode);

        // Requesting FaceWithLiveness when no real biometric engine is connected MUST return 503 ServiceUnavailable
        var dept = await CreateDepartmentAsync(gmClient, "BIO-D1", "واحد تست بیومتریک");
        var emp = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.bio1", "09123006001", SystemRoles.Employee, dept.Id);
        var empClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken), "192.168.50.91");

        var bioPunchResp = await empClient.PostAsJsonAsync("/api/v1/attendance/check-in",
            new AttendancePunchRequest("idem-bio-001", "evt-bio-001", "KIOSK-GATE-01", AttendanceVerificationMethod.FaceWithLiveness));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, bioPunchResp.StatusCode);
    }

    [Fact]
    public async Task ConcurrentCheckIn_WithDifferentIdempotencyKeys_ShouldCreateSingleOpenRecord_AndRejectCompetitorsWithConflict()
    {
        var anonClient = _factory.CreateClient();
        var gm = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.race1", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken), "192.168.50.11");

        var dept = await CreateDepartmentAsync(gmClient, "RACE-D1", "واحد تست همزمانی ۱");
        var emp = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.race1", "09123007001", SystemRoles.Employee, dept.Id);

        // Launch two concurrent check-in HTTP requests with DIFFERENT IdempotencyKeys for the exact same employee
        var client1 = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken), "192.168.50.101");
        var client2 = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken), "192.168.50.102");

        var task1 = client1.PostAsJsonAsync("/api/v1/attendance/check-in", new AttendancePunchRequest("race-diff-key-0001", "race-diff-evt-0001"));
        var task2 = client2.PostAsJsonAsync("/api/v1/attendance/check-in", new AttendancePunchRequest("race-diff-key-0002", "race-diff-evt-0002"));

        var responses = await Task.WhenAll(task1, task2);

        // Exactly ONE request must succeed (201 Created) and the competing request MUST fail cleanly with 409 Conflict (never 500)
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();
        var openCount = await db.AttendanceRecords.CountAsync(r => r.EmployeeId == emp.User.EmployeeId && r.Status == AttendanceRecordStatus.Open);
        var totalRecords = await db.AttendanceRecords.CountAsync(r => r.EmployeeId == emp.User.EmployeeId);
        var totalEvents = await db.AttendanceEvents.CountAsync(e => e.EmployeeId == emp.User.EmployeeId);

        Assert.Equal(1, openCount);
        Assert.Equal(1, totalRecords);
        Assert.Equal(1, totalEvents);
    }

    [Fact]
    public async Task ConcurrentCheckIn_WithSameIdempotencyKey_ShouldReturnConsistentIdempotentResponses_WithoutDuplicatesOrErrors()
    {
        var anonClient = _factory.CreateClient();
        var gm = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.race2", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken), "192.168.50.12");

        var dept = await CreateDepartmentAsync(gmClient, "RACE-D2", "واحد تست همزمانی ۲");
        var emp = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.race2", "09123007002", SystemRoles.Employee, dept.Id);

        // Launch two concurrent check-in HTTP requests carrying the EXACT SAME IdempotencyKey & ClientEventId
        var client1 = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken), "192.168.50.103");
        var client2 = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), emp.AccessToken), "192.168.50.104");

        var sharedPayload = new AttendancePunchRequest("race-same-key-0001", "race-same-evt-0001");
        var task1 = client1.PostAsJsonAsync("/api/v1/attendance/check-in", sharedPayload);
        var task2 = client2.PostAsJsonAsync("/api/v1/attendance/check-in", sharedPayload);

        var responses = await Task.WhenAll(task1, task2);

        // One request creates (201 Created), the concurrent duplicate receives an idempotent replay (200 OK) — zero 409 or 500 errors
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);

        var body1 = (await responses[0].Content.ReadFromJsonAsync<AttendancePunchResponse>())!;
        var body2 = (await responses[1].Content.ReadFromJsonAsync<AttendancePunchResponse>())!;

        Assert.Equal(body1.AttendanceRecordId, body2.AttendanceRecordId);
        Assert.Equal(body1.AttendanceEventId, body2.AttendanceEventId);
        Assert.True(body1.IsDuplicateReplay ^ body2.IsDuplicateReplay);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();
        Assert.Equal(1, await db.AttendanceRecords.CountAsync(r => r.EmployeeId == emp.User.EmployeeId));
        Assert.Equal(1, await db.AttendanceEvents.CountAsync(e => e.EmployeeId == emp.User.EmployeeId));
    }

    [Fact]
    public async Task AttendanceRecords_PartialUniqueIndex_ShouldEnforceSingleOpenRecordPerEmployeeAtDatabaseLevel()
    {
        var anonClient = _factory.CreateClient();
        var gm = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.ux1", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithRemoteIp(AbresanTestFactory.WithBearer(_factory.CreateClient(), gm.AccessToken), "192.168.50.13");

        var dept = await CreateDepartmentAsync(gmClient, "UX-D1", "واحد قید یکتا");
        var emp = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.ux1", "09123007003", SystemRoles.Employee, dept.Id);
        var employeeId = emp.User.EmployeeId!.Value;

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();
        var now = DateTimeOffset.UtcNow;

        // First Open record succeeds
        db.AttendanceRecords.Add(new ABRESAN.Domain.Entities.AttendanceRecord
        {
            EmployeeId = employeeId,
            AttendanceDateIran = DateOnly.FromDateTime(now.UtcDateTime),
            CheckInUtc = now,
            Status = AttendanceRecordStatus.Open,
            CreatedAtUtc = now
        });
        await db.SaveChangesAsync();

        // A second simultaneous Open record for the same employee MUST violate UX_attendance_records_single_open_per_employee
        db.AttendanceRecords.Add(new ABRESAN.Domain.Entities.AttendanceRecord
        {
            EmployeeId = employeeId,
            AttendanceDateIran = DateOnly.FromDateTime(now.UtcDateTime),
            CheckInUtc = now.AddMinutes(1),
            Status = AttendanceRecordStatus.Open,
            CreatedAtUtc = now.AddMinutes(1)
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private static async Task<DepartmentDto> CreateDepartmentAsync(HttpClient gmClient, string code, string name)
    {
        var resp = await gmClient.PostAsJsonAsync("/api/v1/organization/departments", new CreateDepartmentRequest(code, name, null, null));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<DepartmentDto>())!;
    }

    private static async Task<LoginResponse> InviteRegisterAndLoginAsync(
        HttpClient gmClient,
        HttpClient anonClient,
        string username,
        string mobile,
        string roleCode,
        Guid? departmentId)
    {
        var invResp = await gmClient.PostAsJsonAsync("/api/v1/organization/invitations",
            new CreateInvitationRequest(mobile, null, roleCode, departmentId, null, null, 24));
        invResp.EnsureSuccessStatusCode();
        var inv = (await invResp.Content.ReadFromJsonAsync<CreatedInvitationResponse>())!;

        var regResp = await anonClient.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterByInvitationRequest(inv.InvitationCodePlaintext, username, mobile, "StrongPass#2026!", username, "آبرسان", null, null, null));
        regResp.EnsureSuccessStatusCode();

        var loginResp = await anonClient.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(username, "StrongPass#2026!", $"dev-{username}", "Android Test"));
        loginResp.EnsureSuccessStatusCode();
        return (await loginResp.Content.ReadFromJsonAsync<LoginResponse>())!;
    }
}
