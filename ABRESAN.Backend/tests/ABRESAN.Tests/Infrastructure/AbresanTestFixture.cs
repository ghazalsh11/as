using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;
using Xunit;

namespace ABRESAN.Tests.Infrastructure;

public sealed class MutableTestClock : IDateTimeProvider
{
    private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;
    public DateTimeOffset UtcNow => _utcNow;
    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    public void ResetToRealNow() => _utcNow = DateTimeOffset.UtcNow;
}

/// <summary>
/// TestServer-only middleware that assigns Connection.RemoteIpAddress from the test-only X-Test-Remote-Ip header
/// (defaulting to 127.0.0.1) so integration tests can verify Factory LAN, Manager VPN, and spoofed X-Forwarded-For rules.
/// NEVER registered in production code.
/// </summary>
internal sealed class TestRemoteIpStartupFilter : IStartupFilter
{
    public const string HeaderName = "X-Test-Remote-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                var testIp = context.Request.Headers[HeaderName].FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(testIp) && IPAddress.TryParse(testIp, out var parsed))
                {
                    context.Connection.RemoteIpAddress = parsed;
                }
                else
                {
                    context.Connection.RemoteIpAddress ??= IPAddress.Loopback;
                }

                await nextMiddleware();
            });

            next(app);
        };
    }
}

/// <summary>
/// Isolated integration test harness using an ephemeral PostgreSQL 17 Testcontainer.
/// Zero test data ever touches Development or Production databases.
/// </summary>
public sealed class AbresanTestFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .WithDatabase("abresan_test_db")
        .WithUsername("abresan_test")
        .WithPassword(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)))
        .Build();

    public string TestBootstrapSecret { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(36));
    public string TestJwtSigningKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    public MutableTestClock Clock { get; } = new();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
    }

    public new async Task DisposeAsync()
    {
        await _postgres.DisposeAsync();
        await base.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _postgres.GetConnectionString(),
                ["Jwt:SigningKey"] = TestJwtSigningKey,
                ["Jwt:Issuer"] = "abresan-test-issuer",
                ["Jwt:Audience"] = "abresan-test-audience",
                ["Jwt:AccessTokenMinutes"] = "15",
                ["Jwt:RefreshTokenDays"] = "7",
                ["AuthSecurity:MaxFailedLoginAttempts"] = "3",
                ["AuthSecurity:LockoutMinutes"] = "15",
                ["AuthSecurity:MinimumPasswordLength"] = "10",
                ["AuthSecurity:AuthRateLimitPerMinute"] = "200",
                ["Bootstrap:Enabled"] = "true",
                ["Bootstrap:SetupSecret"] = TestBootstrapSecret,
                ["Database:AutoMigrateOnStartup"] = "true",
                ["Swagger:Enabled"] = "true",
                ["NetworkPolicy:EnforceFactoryLanForStandardAttendance"] = "true",
                ["NetworkPolicy:EnforceManagerNetworkPolicy"] = "true",
                ["NetworkPolicy:TrustedProxies:0"] = "127.0.0.1/32",
                ["NetworkPolicy:FactoryLanCidrs:0"] = "127.0.0.1/32",
                ["NetworkPolicy:FactoryLanCidrs:1"] = "192.168.50.0/24",
                ["NetworkPolicy:ManagerVpnCidrs:0"] = "172.20.0.0/16",
                ["Attendance:IncompleteThresholdHours"] = "16",
                ["Attendance:MaxOfflineSyncBatchSize"] = "50",
                ["Attendance:MaxOfflineEventAgeDays"] = "14",
                ["Attendance:DuplicatePunchCooldownSeconds"] = "60"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDateTimeProvider>();
            services.AddSingleton<IDateTimeProvider>(Clock);
            services.AddTransient<IStartupFilter, TestRemoteIpStartupFilter>();
        });
    }

    public static HttpClient WithBearer(HttpClient client, string accessToken)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    public static HttpClient WithRemoteIp(HttpClient client, string ipAddress)
    {
        client.DefaultRequestHeaders.Remove(TestRemoteIpStartupFilter.HeaderName);
        client.DefaultRequestHeaders.Add(TestRemoteIpStartupFilter.HeaderName, ipAddress);
        return client;
    }

    public async Task<LoginResponse> BootstrapSingleManagerAndLoginAsync(
        HttpClient client,
        string username,
        string password,
        string phone = "09121112233")
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/bootstrap/general-managers");
        req.Headers.Add("X-Bootstrap-Secret", TestBootstrapSecret);
        req.Content = JsonContent.Create(new BootstrapGeneralManagersRequest(
        [
            new BootstrapGeneralManagerInput(username, phone, $"{username}@abresan.local", password, "مدیر", "آزمایشی", null)
        ]));

        var bootResp = await client.SendAsync(req);
        bootResp.EnsureSuccessStatusCode();

        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, password, "test-device-gm", "Test Runner"));
        loginResp.EnsureSuccessStatusCode();
        return (await loginResp.Content.ReadFromJsonAsync<LoginResponse>())!;
    }
}
