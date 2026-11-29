using System.Net;
using System.Net.Http.Json;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Enums;
using ABRESAN.Tests.Infrastructure;
using Xunit;

namespace ABRESAN.Tests;

public sealed class AuthorizationAndIsolationTests : IAsyncLifetime
{
    private readonly AbresanTestFactory _factory = new();

    public Task InitializeAsync() => _factory.InitializeAsync();
    public Task DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task RolePermissions_EmployeeUnitIsolation_And_AuditLogScoping_MustBeEnforcedByBackend()
    {
        var anonClient = _factory.CreateClient();
        var gmLogin = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.master", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), gmLogin.AccessToken);

        // Create two independent departments
        var deptAResp = await gmClient.PostAsJsonAsync("/api/v1/organization/departments", new CreateDepartmentRequest("PROD-A", "سالن تولید الف", null, null));
        deptAResp.EnsureSuccessStatusCode();
        var deptA = (await deptAResp.Content.ReadFromJsonAsync<DepartmentDto>())!;

        var deptBResp = await gmClient.PostAsJsonAsync("/api/v1/organization/departments", new CreateDepartmentRequest("PROD-B", "سالن تولید ب", null, null));
        deptBResp.EnsureSuccessStatusCode();
        var deptB = (await deptBResp.Content.ReadFromJsonAsync<DepartmentDto>())!;

        // Invite and register: Employee A (Dept A), Employee B (Dept B), Supervisor A (Dept A), HR, Accounting
        var empA = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.alpha", "09120002001", SystemRoles.Employee, deptA.Id);
        var empB = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.beta", "09120002002", SystemRoles.Employee, deptB.Id);
        var supA = await InviteRegisterAndLoginAsync(gmClient, anonClient, "sup.alpha", "09120002003", SystemRoles.Supervisor, deptA.Id);
        var hr = await InviteRegisterAndLoginAsync(gmClient, anonClient, "hr.officer", "09120002004", SystemRoles.HumanResources, null);
        var acc = await InviteRegisterAndLoginAsync(gmClient, anonClient, "acc.officer", "09120002005", SystemRoles.Accounting, null);

        // 1. Employee A CAN read own profile, CANNOT read Employee B's profile, and gets ONLY self in list
        var empAClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), empA.AccessToken);
        var ownResp = await empAClient.GetAsync("/api/v1/employees/me");
        Assert.Equal(HttpStatusCode.OK, ownResp.StatusCode);

        var empAListResp = await empAClient.GetAsync("/api/v1/employees?page=1&pageSize=50");
        Assert.Equal(HttpStatusCode.OK, empAListResp.StatusCode);
        var empAList = (await empAListResp.Content.ReadFromJsonAsync<PagedResult<EmployeeSummaryDto>>())!;
        Assert.Single(empAList.Items);
        Assert.Equal(empA.User.EmployeeId, empAList.Items[0].Id);

        var otherEmpResp = await empAClient.GetAsync($"/api/v1/employees/{empB.User.EmployeeId}");
        Assert.Equal(HttpStatusCode.Forbidden, otherEmpResp.StatusCode);

        // 2. Supervisor A CAN read Employee A (same unit), CANNOT read Employee B (other unit)
        var supAClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), supA.AccessToken);
        var supSameUnit = await supAClient.GetAsync($"/api/v1/employees/{empA.User.EmployeeId}");
        Assert.Equal(HttpStatusCode.OK, supSameUnit.StatusCode);

        var supOtherUnit = await supAClient.GetAsync($"/api/v1/employees/{empB.User.EmployeeId}");
        Assert.Equal(HttpStatusCode.Forbidden, supOtherUnit.StatusCode);

        // Supervisor list must include Dept A users and exclude Dept B users
        var supListResp = await supAClient.GetAsync("/api/v1/employees?page=1&pageSize=50");
        Assert.Equal(HttpStatusCode.OK, supListResp.StatusCode);
        var supList = (await supListResp.Content.ReadFromJsonAsync<PagedResult<EmployeeSummaryDto>>())!;
        Assert.Contains(supList.Items, e => e.Id == empA.User.EmployeeId);
        Assert.DoesNotContain(supList.Items, e => e.Id == empB.User.EmployeeId);

        // 3. HR CAN read all employees, CANNOT access technical server settings or audit logs
        var hrClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), hr.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await hrClient.GetAsync("/api/v1/employees")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hrClient.GetAsync("/api/v1/system/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hrClient.GetAsync("/api/v1/audit-logs")).StatusCode);

        // 4. Accounting CAN read employees list (read-only), CANNOT create employees, access settings, or read audit logs
        var accClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), acc.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await accClient.GetAsync("/api/v1/employees")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await accClient.GetAsync("/api/v1/system/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await accClient.GetAsync("/api/v1/audit-logs")).StatusCode);
        var accCreateResp = await accClient.PostAsJsonAsync("/api/v1/employees", new CreateEmployeeRequest(null, "تست", "حسابداری", null, "09120009999", null, null, null, null, null));
        Assert.Equal(HttpStatusCode.Forbidden, accCreateResp.StatusCode);

        // 5. Audit log unit isolation: Employee -> 403, Supervisor -> only Dept A / self events, GM -> full visibility
        Assert.Equal(HttpStatusCode.Forbidden, (await empAClient.GetAsync("/api/v1/audit-logs")).StatusCode);

        var supAuditResp = await supAClient.GetAsync("/api/v1/audit-logs?page=1&pageSize=100");
        Assert.Equal(HttpStatusCode.OK, supAuditResp.StatusCode);
        var supAudit = (await supAuditResp.Content.ReadFromJsonAsync<PagedResult<AuditLogDto>>())!;
        Assert.Contains(supAudit.Items, a => a.ActorUserId == empA.User.UserId);
        Assert.DoesNotContain(supAudit.Items, a => a.ActorUserId == empB.User.UserId);

        // 6. General Manager CAN access technical settings and full audit logs
        Assert.Equal(HttpStatusCode.OK, (await gmClient.GetAsync("/api/v1/system/settings")).StatusCode);
        var gmAuditResp = await gmClient.GetAsync("/api/v1/audit-logs?page=1&pageSize=100");
        Assert.Equal(HttpStatusCode.OK, gmAuditResp.StatusCode);
        var gmAudit = (await gmAuditResp.Content.ReadFromJsonAsync<PagedResult<AuditLogDto>>())!;
        Assert.Contains(gmAudit.Items, a => a.ActorUserId == empB.User.UserId);
    }

    [Fact]
    public async Task ThreeGeneralManagersLimit_LastGmProtection_And_RoleDiffUpdate_MustBeEnforced()
    {
        var anonClient = _factory.CreateClient();
        var gm1Login = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.first", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), gm1Login.AccessToken);

        // 1. Last active GM cannot be demoted, deactivated, or self-terminated
        var demoteLastGm = await gmClient.PutAsJsonAsync($"/api/v1/users/{gm1Login.User.UserId}/roles",
            new UpdateUserRolesRequest([SystemRoles.HumanResources], "Attempt to remove last GM"));
        Assert.Equal(HttpStatusCode.Conflict, demoteLastGm.StatusCode);

        var deactivateSelf = await gmClient.PutAsJsonAsync($"/api/v1/users/{gm1Login.User.UserId}/status",
            new ToggleUserStatusRequest(false, "Attempt self deactivation"));
        Assert.Equal(HttpStatusCode.Conflict, deactivateSelf.StatusCode);

        var terminateSelf = await gmClient.PostAsJsonAsync($"/api/v1/employees/{gm1Login.User.EmployeeId}/terminate",
            new TerminateEmployeeRequest("Attempt self termination", null));
        Assert.Equal(HttpStatusCode.Conflict, terminateSelf.StatusCode);

        // 2. Invite GM #2 and GM #3 (total active GMs = 3)
        var gm2 = await InviteRegisterAndLoginAsync(gmClient, anonClient, "gm.second", "09120003002", SystemRoles.GeneralManager, null);
        var gm3 = await InviteRegisterAndLoginAsync(gmClient, anonClient, "gm.third", "09120003003", SystemRoles.GeneralManager, null);
        Assert.Contains(SystemRoles.GeneralManager, gm2.User.Roles);
        Assert.Contains(SystemRoles.GeneralManager, gm3.User.Roles);

        // 3. Promoting a 4th user to GeneralManager must fail with 409 Conflict
        var sup = await InviteRegisterAndLoginAsync(gmClient, anonClient, "sup.promote", "09120003004", SystemRoles.Supervisor, null);
        var promoteTo4thGm = await gmClient.PutAsJsonAsync($"/api/v1/users/{sup.User.UserId}/roles",
            new UpdateUserRolesRequest([SystemRoles.GeneralManager], "Attempt 4th GM promotion"));
        Assert.Equal(HttpStatusCode.Conflict, promoteTo4thGm.StatusCode);

        // 4. Inviting & registering a 4th GeneralManager must also fail with 409 Conflict
        var gm4InvResp = await gmClient.PostAsJsonAsync("/api/v1/organization/invitations",
            new CreateInvitationRequest("09120003005", null, SystemRoles.GeneralManager, null, null, null, 24));
        gm4InvResp.EnsureSuccessStatusCode();
        var gm4Inv = (await gm4InvResp.Content.ReadFromJsonAsync<CreatedInvitationResponse>())!;

        var gm4RegResp = await anonClient.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterByInvitationRequest(gm4Inv.InvitationCodePlaintext, "gm.fourth", "09120003005", "StrongPass#2026!", "مدیر", "چهارم", null, null, null));
        Assert.Equal(HttpStatusCode.Conflict, gm4RegResp.StatusCode);

        // 5. Diff-based role update preserving an existing role ([Supervisor] -> [Supervisor, HumanResources]) must succeed (204)
        var keepAndAddRoleResp = await gmClient.PutAsJsonAsync($"/api/v1/users/{sup.User.UserId}/roles",
            new UpdateUserRolesRequest([SystemRoles.Supervisor, SystemRoles.HumanResources], "Add HR role while keeping Supervisor"));
        Assert.Equal(HttpStatusCode.NoContent, keepAndAddRoleResp.StatusCode);

        var updatedUserResp = await gmClient.GetAsync($"/api/v1/users/{sup.User.UserId}");
        Assert.Equal(HttpStatusCode.OK, updatedUserResp.StatusCode);
        var updatedUser = (await updatedUserResp.Content.ReadFromJsonAsync<UserDetailDto>())!;
        Assert.Contains(SystemRoles.Supervisor, updatedUser.Roles);
        Assert.Contains(SystemRoles.HumanResources, updatedUser.Roles);
    }

    [Fact]
    public async Task EmployeeTermination_ShouldPreserveRecords_RevokeAccessImmediately_And_BlockHrFromTerminatingGm()
    {
        var anonClient = _factory.CreateClient();
        var gmLogin = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.hrtest", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), gmLogin.AccessToken);

        var hr = await InviteRegisterAndLoginAsync(gmClient, anonClient, "hr.manager", "09120004001", SystemRoles.HumanResources, null);
        var worker = await InviteRegisterAndLoginAsync(gmClient, anonClient, "emp.worker", "09120004002", SystemRoles.Employee, null);

        var hrClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), hr.AccessToken);
        var workerClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), worker.AccessToken);

        // 1. HR MUST NOT be allowed to terminate a General Manager -> 403 Forbidden
        var hrTerminateGm = await hrClient.PostAsJsonAsync($"/api/v1/employees/{gmLogin.User.EmployeeId}/terminate",
            new TerminateEmployeeRequest("Unauthorized attempt to terminate GM", null));
        Assert.Equal(HttpStatusCode.Forbidden, hrTerminateGm.StatusCode);

        // 2. HR terminates regular worker -> 204 No Content
        var terminateResp = await hrClient.PostAsJsonAsync($"/api/v1/employees/{worker.User.EmployeeId}/terminate",
            new TerminateEmployeeRequest("اتمام قرارداد همکاری", null));
        Assert.Equal(HttpStatusCode.NoContent, terminateResp.StatusCode);

        // 3. Worker's active JWT is invalidated immediately (401), and future login is blocked (403)
        Assert.Equal(HttpStatusCode.Unauthorized, (await workerClient.GetAsync("/api/v1/employees/me")).StatusCode);

        var postTermLogin = await anonClient.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest("emp.worker", "StrongPass#2026!", null, null));
        Assert.Equal(HttpStatusCode.Forbidden, postTermLogin.StatusCode);

        // 4. Personnel record & status history are preserved (not hard-deleted)
        var preservedResp = await hrClient.GetAsync($"/api/v1/employees/{worker.User.EmployeeId}");
        Assert.Equal(HttpStatusCode.OK, preservedResp.StatusCode);
        var preserved = (await preservedResp.Content.ReadFromJsonAsync<EmployeeDetailDto>())!;
        Assert.Equal(EmploymentStatus.Terminated, preserved.Status);
        Assert.True(preserved.IsArchived);
        Assert.NotNull(preserved.TerminationDateUtc);

        var historyResp = await hrClient.GetAsync($"/api/v1/employees/{worker.User.EmployeeId}/status-history");
        Assert.Equal(HttpStatusCode.OK, historyResp.StatusCode);
        var history = (await historyResp.Content.ReadFromJsonAsync<List<EmployeeStatusHistoryDto>>())!;
        Assert.Single(history);
        Assert.Equal(EmploymentStatus.Active, history[0].PreviousStatus);
        Assert.Equal(EmploymentStatus.Terminated, history[0].NewStatus);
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
