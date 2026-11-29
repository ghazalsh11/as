using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Domain.Contracts;
using ABRESAN.Infrastructure.Security;

namespace ABRESAN.Api.Security;

public sealed class HttpCurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly INetworkAccessPolicy _networkPolicy;

    public HttpCurrentUserService(
        IHttpContextAccessor httpContextAccessor,
        INetworkAccessPolicy networkPolicy)
    {
        _httpContextAccessor = httpContextAccessor;
        _networkPolicy = networkPolicy;
    }

    private HttpContext? Context => _httpContextAccessor.HttpContext;
    private ClaimsPrincipal? Principal => Context?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId
    {
        get
        {
            var raw = Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub)
                      ?? Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    public string? Username =>
        Principal?.FindFirstValue(JwtRegisteredClaimNames.UniqueName)
        ?? Principal?.Identity?.Name;

    public string? SecurityStamp =>
        Principal?.FindFirstValue(JwtTokenService.SecurityStampClaimType);

    public IReadOnlyCollection<string> Roles =>
        Principal?.FindAll(ClaimTypes.Role).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToArray()
        ?? Array.Empty<string>();

    public IReadOnlyCollection<string> Permissions =>
        Principal?.FindAll(JwtTokenService.PermissionClaimType).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToArray()
        ?? Array.Empty<string>();

    public string RequestId =>
        Context?.TraceIdentifier ?? Guid.NewGuid().ToString("N");

    public string? CorrelationId =>
        Context?.Items.TryGetValue("X-Correlation-Id", out var val) == true ? val?.ToString() : null;

    public NetworkAccessEvaluation NetworkEvaluation
    {
        get
        {
            if (Context is null)
            {
                return new NetworkAccessEvaluation(
                    ResolvedClientIp: null,
                    IsViaTrustedProxy: false,
                    Zone: ABRESAN.Domain.Enums.NetworkZone.PublicUntrusted,
                    IsAllowedForStandardAttendance: false,
                    IsAllowedForManagerRemoteAccess: false,
                    ReasonCode: "NO_HTTP_CONTEXT");
            }

            var forwarded = Context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
            return _networkPolicy.Evaluate(Context.Connection.RemoteIpAddress, forwarded);
        }
    }

    public string? ClientIpAddress => NetworkEvaluation.ResolvedClientIp?.ToString();

    public string? UserAgent =>
        Context?.Request.Headers.UserAgent.ToString();

    public string? HttpMethod => Context?.Request.Method;
    public string? RequestPath => Context?.Request.Path.Value;

    public bool HasRole(string roleCode) =>
        Roles.Contains(roleCode, StringComparer.Ordinal);

    public bool HasPermission(string permissionCode) =>
        Permissions.Contains(permissionCode, StringComparer.Ordinal);
}
