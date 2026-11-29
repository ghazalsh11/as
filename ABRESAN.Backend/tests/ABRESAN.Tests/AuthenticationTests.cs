using System.Net;
using System.Net.Http.Json;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Common;
using ABRESAN.Tests.Infrastructure;
using Xunit;

namespace ABRESAN.Tests;

public sealed class AuthenticationTests : IAsyncLifetime
{
    private readonly AbresanTestFactory _factory = new();

    public Task InitializeAsync() => _factory.InitializeAsync();
    public Task DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Bootstrap_ShouldRejectInvalidSecret_AndAllowUpToThreeManagersOnlyOnce()
    {
        var client = _factory.CreateClient();

        // Wrong secret -> 403
        using var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/bootstrap/general-managers");
        badReq.Headers.Add("X-Bootstrap-Secret", "wrong-secret");
        badReq.Content = JsonContent.Create(new BootstrapGeneralManagersRequest(
        [
            new BootstrapGeneralManagerInput("gm.one", "09120001001", null, "StrongPass#2026!", "علی", "رضایی", null)
        ]));
        var badResp = await client.SendAsync(badReq);
        Assert.Equal(HttpStatusCode.Forbidden, badResp.StatusCode);

        // 4 managers -> 400 validation error
        using var fourReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/bootstrap/general-managers");
        fourReq.Headers.Add("X-Bootstrap-Secret", _factory.TestBootstrapSecret);
        fourReq.Content = JsonContent.Create(new BootstrapGeneralManagersRequest(
        [
            new BootstrapGeneralManagerInput("gm.1", "09120001001", null, "StrongPass#2026!", "یک", "مدیر", null),
            new BootstrapGeneralManagerInput("gm.2", "09120001002", null, "StrongPass#2026!", "دو", "مدیر", null),
            new BootstrapGeneralManagerInput("gm.3", "09120001003", null, "StrongPass#2026!", "سه", "مدیر", null),
            new BootstrapGeneralManagerInput("gm.4", "09120001004", null, "StrongPass#2026!", "چهار", "مدیر", null)
        ]));
        var fourResp = await client.SendAsync(fourReq);
        Assert.Equal(HttpStatusCode.BadRequest, fourResp.StatusCode);

        // Valid 3 independent managers -> 201 Created
        using var okReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/bootstrap/general-managers");
        okReq.Headers.Add("X-Bootstrap-Secret", _factory.TestBootstrapSecret);
        okReq.Content = JsonContent.Create(new BootstrapGeneralManagersRequest(
        [
            new BootstrapGeneralManagerInput("gm.alpha", "09120001001", null, "StrongPass#2026!", "مدیر", "اول", null),
            new BootstrapGeneralManagerInput("gm.beta", "09120001002", null, "StrongPass#2026!", "مدیر", "دوم", null),
            new BootstrapGeneralManagerInput("gm.gamma", "09120001003", null, "StrongPass#2026!", "مدیر", "سوم", null)
        ]));
        var okResp = await client.SendAsync(okReq);
        Assert.Equal(HttpStatusCode.Created, okResp.StatusCode);

        var createdManagers = await okResp.Content.ReadFromJsonAsync<List<AuthenticatedUserDto>>();
        Assert.NotNull(createdManagers);
        Assert.Equal(3, createdManagers!.Count);
        Assert.Equal(3, createdManagers.Select(m => m.PersonnelCode).Distinct().Count());

        // Repeat bootstrap -> 409 Conflict
        using var repeatReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/bootstrap/general-managers");
        repeatReq.Headers.Add("X-Bootstrap-Secret", _factory.TestBootstrapSecret);
        repeatReq.Content = JsonContent.Create(new BootstrapGeneralManagersRequest(
        [
            new BootstrapGeneralManagerInput("gm.delta", "09120001004", null, "StrongPass#2026!", "مدیر", "چهارم", null)
        ]));
        var repeatResp = await client.SendAsync(repeatReq);
        Assert.Equal(HttpStatusCode.Conflict, repeatResp.StatusCode);
    }

    [Fact]
    public async Task Login_Lockout_RefreshRotation_ReuseDetection_And_SessionRevocation()
    {
        var client = _factory.CreateClient();
        var login = await _factory.BootstrapSingleManagerAndLoginAsync(client, "gm.security", "StrongPass#2026!");

        // 1. Refresh rotates token
        var refreshResp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(login.RefreshToken, "test-device-gm"));
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
        var rotated = (await refreshResp.Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.NotEqual(login.RefreshToken, rotated.RefreshToken);

        // 2. Reusing the OLD refresh token triggers reuse detection -> 401 and revokes rotated token too!
        var replayResp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(login.RefreshToken, "test-device-gm"));
        Assert.Equal(HttpStatusCode.Unauthorized, replayResp.StatusCode);

        var postReplayResp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(rotated.RefreshToken, "test-device-gm"));
        Assert.Equal(HttpStatusCode.Unauthorized, postReplayResp.StatusCode);

        // 3. Re-login and test active sessions listing, single session revoke (with empty body), and revoke-all
        var freshLoginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("gm.security", "StrongPass#2026!", "dev-2", "Phone 2"));
        freshLoginResp.EnsureSuccessStatusCode();
        var fresh = (await freshLoginResp.Content.ReadFromJsonAsync<LoginResponse>())!;

        var secondDeviceResp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("gm.security", "StrongPass#2026!", "dev-3", "Phone 3"));
        secondDeviceResp.EnsureSuccessStatusCode();
        var secondDevice = (await secondDeviceResp.Content.ReadFromJsonAsync<LoginResponse>())!;

        var authedClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), fresh.AccessToken);
        var sessionsResp = await authedClient.GetAsync("/api/v1/auth/sessions");
        Assert.Equal(HttpStatusCode.OK, sessionsResp.StatusCode);
        var sessions = (await sessionsResp.Content.ReadFromJsonAsync<List<ActiveSessionDto>>())!;
        Assert.Equal(2, sessions.Count);

        // Revoke one specific session without a JSON body (EmptyBodyBehavior.Allow)
        var targetSession = sessions.First(s => s.DeviceName == "Phone 3");
        var singleRevokeResp = await authedClient.PostAsync($"/api/v1/auth/sessions/{targetSession.SessionId}/revoke", null);
        Assert.Equal(HttpStatusCode.NoContent, singleRevokeResp.StatusCode);

        // Refreshing the revoked single session must fail with 401
        var revokedDeviceRefresh = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(secondDevice.RefreshToken, "dev-3"));
        Assert.Equal(HttpStatusCode.Unauthorized, revokedDeviceRefresh.StatusCode);

        // Logout with empty body must succeed (204)
        var emptyLogoutResp = await authedClient.PostAsync("/api/v1/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, emptyLogoutResp.StatusCode);

        // Revoke-all immediately invalidates the active access token via SecurityStamp
        var revokeResp = await authedClient.PostAsync("/api/v1/auth/sessions/revoke-all", null);
        Assert.Equal(HttpStatusCode.NoContent, revokeResp.StatusCode);

        var afterRevoke = await authedClient.GetAsync("/api/v1/employees/me");
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke.StatusCode);

        // 4. Failed logins trigger account lockout (MaxFailedLoginAttempts = 3 in test config)
        for (var i = 0; i < 3; i++)
        {
            var fail = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("gm.security", "WrongPassword#99!", null, null));
            Assert.Equal(HttpStatusCode.Unauthorized, fail.StatusCode);
        }

        var lockedResp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("gm.security", "StrongPass#2026!", null, null));
        Assert.Equal(HttpStatusCode.TooManyRequests, lockedResp.StatusCode);
    }

    [Fact]
    public async Task ExpiredAccessToken_And_ExpiredRefreshToken_ShouldBeRejectedWith401()
    {
        var client = _factory.CreateClient();
        // Issue tokens dated 20 minutes in the past by rolling test clock back before login
        _factory.Clock.Advance(TimeSpan.FromMinutes(-20));
        var expiredAccessLogin = await _factory.BootstrapSingleManagerAndLoginAsync(client, "gm.expired", "StrongPass#2026!");
        _factory.Clock.ResetToRealNow();

        // Expired access token -> 401
        var authedClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), expiredAccessLogin.AccessToken);
        var accessResp = await authedClient.GetAsync("/api/v1/employees/me");
        Assert.Equal(HttpStatusCode.Unauthorized, accessResp.StatusCode);

        // Advance clock past RefreshTokenDays (7 days) -> expired refresh token -> 401
        _factory.Clock.Advance(TimeSpan.FromDays(8));
        var refreshResp = await client.PostAsJsonAsync("/api/v1/auth/refresh",
            new RefreshTokenRequest(expiredAccessLogin.RefreshToken, "test-device-gm"));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshResp.StatusCode);
        _factory.Clock.ResetToRealNow();
    }

    [Fact]
    public async Task ChangePassword_ShouldInvalidateExistingTokens_And_AllowNewPasswordLogin()
    {
        var client = _factory.CreateClient();
        var login = await _factory.BootstrapSingleManagerAndLoginAsync(client, "gm.pwchange", "InitialPass#2026!");
        var authedClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), login.AccessToken);

        // Change password -> 204
        var changeResp = await authedClient.PostAsJsonAsync("/api/v1/auth/change-password",
            new ChangePasswordRequest("InitialPass#2026!", "UpdatedPass#2026!"));
        Assert.Equal(HttpStatusCode.NoContent, changeResp.StatusCode);

        // Old access token must immediately be rejected (SecurityStamp rotated)
        Assert.Equal(HttpStatusCode.Unauthorized, (await authedClient.GetAsync("/api/v1/employees/me")).StatusCode);

        // Old refresh token must be rejected
        var oldRefreshResp = await client.PostAsJsonAsync("/api/v1/auth/refresh",
            new RefreshTokenRequest(login.RefreshToken, "test-device-gm"));
        Assert.Equal(HttpStatusCode.Unauthorized, oldRefreshResp.StatusCode);

        // Old password must fail; new password must succeed
        var oldLoginResp = await client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest("gm.pwchange", "InitialPass#2026!", null, null));
        Assert.Equal(HttpStatusCode.Unauthorized, oldLoginResp.StatusCode);

        var newLoginResp = await client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest("gm.pwchange", "UpdatedPass#2026!", "dev-new", "Android"));
        Assert.Equal(HttpStatusCode.OK, newLoginResp.StatusCode);

        // Verify OTP provider explicitly reports NotConfigured (no fake SMS provider)
        var newLogin = (await newLoginResp.Content.ReadFromJsonAsync<LoginResponse>())!;
        var newAuthedClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), newLogin.AccessToken);
        var otpResp = await newAuthedClient.GetAsync("/api/v1/auth/otp/status");
        Assert.Equal(HttpStatusCode.OK, otpResp.StatusCode);
        var otpStatus = (await otpResp.Content.ReadFromJsonAsync<OtpStatusResponse>())!;
        Assert.Equal("NotConfigured", otpStatus.State);
    }

    [Fact]
    public async Task ControlledInvitationRegistration_ShouldEnforcePhoneMatch_SingleUse_And_Revocation()
    {
        var anonClient = _factory.CreateClient();
        var gmLogin = await _factory.BootstrapSingleManagerAndLoginAsync(anonClient, "gm.inviter", "StrongPass#2026!");
        var gmClient = AbresanTestFactory.WithBearer(_factory.CreateClient(), gmLogin.AccessToken);

        // Create invitation #1
        var inv1Resp = await gmClient.PostAsJsonAsync("/api/v1/organization/invitations",
            new CreateInvitationRequest("09123334455", null, SystemRoles.Employee, null, null, null, 24));
        Assert.Equal(HttpStatusCode.Created, inv1Resp.StatusCode);
        var inv1 = (await inv1Resp.Content.ReadFromJsonAsync<CreatedInvitationResponse>())!;

        // Wrong phone number -> 400
        var mismatchResp = await anonClient.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterByInvitationRequest(inv1.InvitationCodePlaintext, "emp.mismatch", "09129998877", "StrongPass#2026!", "تست", "اول", null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, mismatchResp.StatusCode);

        // Valid phone (normalized +98 matches 0912) -> 201
        var validRegResp = await anonClient.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterByInvitationRequest(inv1.InvitationCodePlaintext, "emp.valid", "+989123334455", "StrongPass#2026!", "کارمند", "معتبر", null, null, null));
        Assert.Equal(HttpStatusCode.Created, validRegResp.StatusCode);

        // Reuse same invitation code -> 400
        var reuseResp = await anonClient.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterByInvitationRequest(inv1.InvitationCodePlaintext, "emp.reuse", "09123334455", "StrongPass#2026!", "تست", "تکراری", null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, reuseResp.StatusCode);

        // Create invitation #2 and revoke it -> registration must fail (400)
        var inv2Resp = await gmClient.PostAsJsonAsync("/api/v1/organization/invitations",
            new CreateInvitationRequest("09123334466", null, SystemRoles.Employee, null, null, null, 24));
        inv2Resp.EnsureSuccessStatusCode();
        var inv2 = (await inv2Resp.Content.ReadFromJsonAsync<CreatedInvitationResponse>())!;

        var revokeInvResp = await gmClient.PostAsync($"/api/v1/organization/invitations/{inv2.InvitationId}/revoke?reason=TestRevoke", null);
        Assert.Equal(HttpStatusCode.NoContent, revokeInvResp.StatusCode);

        var revokedRegResp = await anonClient.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterByInvitationRequest(inv2.InvitationCodePlaintext, "emp.revoked", "09123334466", "StrongPass#2026!", "کارمند", "لغو", null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, revokedRegResp.StatusCode);
    }
}
