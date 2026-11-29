using System.Net;
using System.Net.Http.Json;
using ABRESAN.Application.Common.Options;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Enums;
using ABRESAN.Infrastructure.Persistence;
using ABRESAN.Infrastructure.Security;
using ABRESAN.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace ABRESAN.Tests;

public sealed class AuditLogAndValidationTests : IAsyncLifetime
{
    private readonly AbresanTestFactory _factory = new();

    public Task InitializeAsync() => _factory.InitializeAsync();
    public Task DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task AuditLogs_ShouldRecordSecurityEvents_RedactSecrets_AndRejectAllMutationHttpMethods()
    {
        var anonClient = _factory.CreateClient();
        var gmLogin = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.auditor", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), gmLogin.AccessToken);

        // Trigger a failed login attempt
        await anonClient.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("gm.auditor", "BadSecret#999!", null, null));

        // Save a secret system setting
        var setResp = await gmClient.PutAsJsonAsync("/api/v1/system/settings",
            new UpsertSystemSettingRequest("sms.gateway.api_key", "TOP_SECRET_VALUE_999", "string", "Integrations", "کلید درگاه پیامک", true, "تست مخفی‌سازی کلید"));
        setResp.EnsureSuccessStatusCode();
        var savedSetting = (await setResp.Content.ReadFromJsonAsync<SystemSettingDto>())!;
        Assert.Equal("********", savedSetting.Value);

        // Query audit logs
        var auditResp = await gmClient.GetAsync("/api/v1/audit-logs?page=1&pageSize=50");
        auditResp.EnsureSuccessStatusCode();
        var rawJson = await auditResp.Content.ReadAsStringAsync();

        Assert.Contains("LOGIN_FAILED_INVALID_PASSWORD", rawJson);
        Assert.Contains("SYSTEM_SETTING_UPSERTED", rawJson);
        Assert.DoesNotContain("TOP_SECRET_VALUE_999", rawJson);
        Assert.DoesNotContain("StrongPass#2026!", rawJson);
        Assert.DoesNotContain("BadSecret#999!", rawJson);

        // Audit logs must NOT expose POST, PUT, or DELETE endpoints (405 Method Not Allowed)
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await gmClient.DeleteAsync("/api/v1/audit-logs")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await gmClient.PostAsJsonAsync("/api/v1/audit-logs", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await gmClient.PutAsJsonAsync("/api/v1/audit-logs", new { })).StatusCode);
    }

    [Fact]
    public async Task IdempotencyMiddleware_ShouldReplayIdenticalPost_RejectPayloadMismatch_AndNeverCacheAuthTokens()
    {
        var anonClient = _factory.CreateClient();
        var gmLogin = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.idemp", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), gmLogin.AccessToken);

        const string idempKey = "dept-create-key-001";
        var payload = new CreateDepartmentRequest("IDEMP-1", "واحد تست Idempotency", null, null);

        // 1. First request creates department -> 201 Created
        using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/organization/departments");
        req1.Headers.Add("Idempotency-Key", idempKey);
        req1.Content = JsonContent.Create(payload);
        var resp1 = await gmClient.SendAsync(req1);
        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);
        var created1 = (await resp1.Content.ReadFromJsonAsync<DepartmentDto>())!;

        // 2. Identical retry replays exact response without duplicate insert
        using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/organization/departments");
        req2.Headers.Add("Idempotency-Key", idempKey);
        req2.Content = JsonContent.Create(payload);
        var resp2 = await gmClient.SendAsync(req2);
        Assert.Equal(HttpStatusCode.Created, resp2.StatusCode);
        Assert.True(resp2.Headers.TryGetValues("X-Idempotent-Replayed", out var replayHeader) && replayHeader.Contains("true"));
        var created2 = (await resp2.Content.ReadFromJsonAsync<DepartmentDto>())!;
        Assert.Equal(created1.Id, created2.Id);

        // 3. Reusing the same Idempotency-Key with a DIFFERENT payload -> 409 Conflict
        using var req3 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/organization/departments");
        req3.Headers.Add("Idempotency-Key", idempKey);
        req3.Content = JsonContent.Create(new CreateDepartmentRequest("IDEMP-2", "بدنه متفاوت", null, null));
        var resp3 = await gmClient.SendAsync(req3);
        Assert.Equal(HttpStatusCode.Conflict, resp3.StatusCode);

        // 4. Auth endpoints MUST NOT be cached in idempotency_records (protects plaintext JWT/Refresh tokens)
        using var authReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login");
        authReq.Headers.Add("Idempotency-Key", "auth-must-not-cache-001");
        authReq.Content = JsonContent.Create(new LoginRequest("gm.idemp", "StrongPass#2026!", "dev-idemp", "Test"));
        var authResp = await anonClient.SendAsync(authReq);
        Assert.Equal(HttpStatusCode.OK, authResp.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AbresanDbContext>();
        var cachedAuth = await db.IdempotencyRecords.AnyAsync(r => r.IdempotencyKey == "auth-must-not-cache-001");
        Assert.False(cachedAuth);
    }

    [Fact]
    public async Task ValidationErrors_And_NotFound_ShouldReturnProblemDetails()
    {
        var client = _factory.CreateClient();
        var gmLogin = await _factory.BootstrapSingleManagerAndLoginAsync(client, "gm.validator", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), gmLogin.AccessToken);

        // Invalid DTO -> 400 ValidationProblemDetails
        var invalidResp = await gmClient.PostAsJsonAsync("/api/v1/employees",
            new CreateEmployeeRequest(null, "", "", "123", "not-a-phone", null, null, null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, invalidResp.StatusCode);
        var problem = await invalidResp.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.NotEmpty(problem!.Errors);

        // Non-existent DepartmentId -> 404 ProblemDetails (not 500 FK error)
        var missingDeptResp = await gmClient.PostAsJsonAsync("/api/v1/employees",
            new CreateEmployeeRequest(null, "تست", "واحد", null, "09121234567", Guid.NewGuid(), null, null, null, null));
        Assert.Equal(HttpStatusCode.NotFound, missingDeptResp.StatusCode);

        // Missing record -> 404 ProblemDetails
        var notFoundResp = await gmClient.GetAsync($"/api/v1/employees/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, notFoundResp.StatusCode);
        var notFoundProblem = await notFoundResp.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(notFoundProblem);
        Assert.Equal(404, notFoundProblem!.Status);
    }

    [Fact]
    public void NetworkAccessPolicy_ShouldIgnoreSpoofedForwardedForFromUntrustedPeer()
    {
        var policy = new NetworkAccessPolicyService(Options.Create(new NetworkPolicyOptions
        {
            EnforceFactoryLanForStandardAttendance = true,
            TrustedProxies = ["10.10.0.5/32"],
            FactoryLanCidrs = ["192.168.50.0/24"],
            ManagerVpnCidrs = ["172.20.0.0/16"]
        }));

        // Untrusted public peer trying to spoof Factory LAN IP in X-Forwarded-For -> MUST BE REJECTED
        var spoofed = policy.Evaluate(IPAddress.Parse("203.0.113.45"), "192.168.50.10");
        Assert.Equal(NetworkZone.PublicUntrusted, spoofed.Zone);
        Assert.False(spoofed.IsAllowedForStandardAttendance);
        Assert.False(spoofed.IsViaTrustedProxy);

        // Trusted Reverse Proxy forwarding real Factory LAN client IP -> ALLOWED
        var trustedLan = policy.Evaluate(IPAddress.Parse("10.10.0.5"), "192.168.50.10");
        Assert.Equal(NetworkZone.FactoryInternalNetwork, trustedLan.Zone);
        Assert.True(trustedLan.IsAllowedForStandardAttendance);
        Assert.True(trustedLan.IsViaTrustedProxy);

        // Manager VPN client via Trusted Proxy -> allowed for manager remote access, blocked for standard attendance
        var managerVpn = policy.Evaluate(IPAddress.Parse("10.10.0.5"), "172.20.1.14");
        Assert.Equal(NetworkZone.TrustedVpnGateway, managerVpn.Zone);
        Assert.False(managerVpn.IsAllowedForStandardAttendance);
        Assert.True(managerVpn.IsAllowedForManagerRemoteAccess);
    }
}
