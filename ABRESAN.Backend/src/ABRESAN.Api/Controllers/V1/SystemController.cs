using ABRESAN.Api.Common;
using ABRESAN.Api.Security;
using ABRESAN.Application.DTOs;
using ABRESAN.Application.Services;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Contracts;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ABRESAN.Api.Controllers.V1;

[ApiController]
[Route("api/v1/system")]
[Authorize]
[Produces("application/json")]
public sealed class SystemController : ControllerBase
{
    private const string DisplayTimeZoneId = "Asia/Tehran";

    private readonly SystemSettingService _settingService;
    private readonly AuthService _authService;
    private readonly INetworkAccessPolicy _networkPolicy;
    private readonly IDateTimeProvider _clock;
    private readonly IHostEnvironment _environment;

    public SystemController(
        SystemSettingService settingService,
        AuthService authService,
        INetworkAccessPolicy networkPolicy,
        IDateTimeProvider clock,
        IHostEnvironment environment)
    {
        _settingService = settingService;
        _authService = authService;
        _networkPolicy = networkPolicy;
        _clock = clock;
        _environment = environment;
    }

    [HttpGet("overview")]
    [ProducesResponseType(typeof(SystemOverviewDto), StatusCodes.Status200OK)]
    public IActionResult GetOverview()
    {
        return Ok(new SystemOverviewDto(
            ApplicationName: "ABRESAN Factory Management Backend",
            Environment: _environment.EnvironmentName,
            ServerUtcNow: _clock.UtcNow,
            DisplayTimeZoneId: DisplayTimeZoneId,
            OtpStatus: _authService.GetOtpStatus(),
            Modules: ModuleRegistry.All));
    }

    [HttpGet("network-policy/evaluate")]
    [RequirePermission(SystemPermissions.SystemSettingsRead)]
    [ProducesResponseType(typeof(NetworkDiagnosticsDto), StatusCodes.Status200OK)]
    public IActionResult EvaluateCurrentNetwork()
    {
        var forwarded = HttpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        var eval = _networkPolicy.Evaluate(HttpContext.Connection.RemoteIpAddress, forwarded);

        return Ok(new NetworkDiagnosticsDto(
            eval.ResolvedClientIp?.ToString(),
            eval.IsViaTrustedProxy,
            eval.Zone.ToString(),
            eval.IsAllowedForStandardAttendance,
            eval.IsAllowedForManagerRemoteAccess,
            eval.ReasonCode,
            _clock.UtcNow,
            DisplayTimeZoneId));
    }

    [HttpGet("settings")]
    [RequirePermission(SystemPermissions.SystemSettingsRead)]
    [ProducesResponseType(typeof(IReadOnlyList<SystemSettingDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
        => Ok(await _settingService.GetAllAsync(ct));

    [HttpPut("settings")]
    [RequirePermission(SystemPermissions.SystemSettingsManage)]
    [ProducesResponseType(typeof(SystemSettingDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpsertSetting(
        [FromBody] UpsertSystemSettingRequest request,
        [FromServices] IValidator<UpsertSystemSettingRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _settingService.UpsertAsync(request, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }
}
