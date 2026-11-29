using ABRESAN.Api.Common;
using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Application.DTOs;
using ABRESAN.Application.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;

namespace ABRESAN.Api.Controllers.V1;

[ApiController]
[Route("api/v1/auth")]
[Produces("application/json")]
public sealed class AuthController : ControllerBase
{
    private readonly AuthService _authService;
    private readonly ICurrentUserService _currentUser;

    public AuthController(AuthService authService, ICurrentUserService currentUser)
    {
        _authService = authService;
        _currentUser = currentUser;
    }

    [HttpGet("bootstrap/status")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(BootstrapStatusResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetBootstrapStatus(CancellationToken ct)
    {
        var status = await _authService.GetBootstrapStatusAsync(ct);
        return Ok(status);
    }

    /// <summary>
    /// Controlled one-time creation of 1 to 3 independent General Manager accounts.
    /// Requires X-Bootstrap-Secret matching Bootstrap:SetupSecret configured outside source code.
    /// </summary>
    [HttpPost("bootstrap/general-managers")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [ProducesResponseType(typeof(IReadOnlyList<AuthenticatedUserDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> BootstrapGeneralManagers(
        [FromBody] BootstrapGeneralManagersRequest request,
        [FromServices] IValidator<BootstrapGeneralManagersRequest> validator,
        [FromHeader(Name = "X-Bootstrap-Secret")] string? bootstrapSecret,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _authService.BootstrapGeneralManagersAsync(request, bootstrapSecret, ct);
        return result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : this.ToProblemResult(result.Error);
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequest request,
        [FromServices] IValidator<LoginRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _authService.LoginAsync(request, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(
        [FromBody] RefreshTokenRequest request,
        [FromServices] IValidator<RefreshTokenRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _authService.RefreshAsync(request, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [ProducesResponseType(typeof(AuthenticatedUserDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RegisterByInvitation(
        [FromBody] RegisterByInvitationRequest request,
        [FromServices] IValidator<RegisterByInvitationRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _authService.RegisterByInvitationAsync(request, ct);
        return result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : this.ToProblemResult(result.Error);
    }

    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] LogoutRequest? request,
        CancellationToken ct)
    {
        var result = await _authService.LogoutAsync(request ?? new LogoutRequest(null), ct);
        return result.IsSuccess ? NoContent() : this.ToProblemResult(result.Error);
    }

    [HttpGet("sessions")]
    [Authorize]
    [ProducesResponseType(typeof(IReadOnlyList<ActiveSessionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMySessions(CancellationToken ct)
    {
        var result = await _authService.GetMyActiveSessionsAsync(ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPost("sessions/{sessionId:guid}/revoke")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RevokeSession(
        Guid sessionId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RevokeSessionRequest? body,
        CancellationToken ct)
    {
        var result = await _authService.RevokeSessionAsync(sessionId, body?.Reason, ct);
        return result.IsSuccess ? NoContent() : this.ToProblemResult(result.Error);
    }

    [HttpPost("sessions/revoke-all")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RevokeAllMySessions(CancellationToken ct)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Unauthorized();
        }

        var result = await _authService.RevokeAllSessionsForUserAsync(
            _currentUser.UserId.Value,
            "User requested revocation of all active sessions.",
            ct);

        return result.IsSuccess ? NoContent() : this.ToProblemResult(result.Error);
    }

    [HttpPost("change-password")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequest request,
        [FromServices] IValidator<ChangePasswordRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _authService.ChangePasswordAsync(request, ct);
        return result.IsSuccess ? NoContent() : this.ToProblemResult(result.Error);
    }

    [HttpGet("otp/status")]
    [Authorize]
    [ProducesResponseType(typeof(OtpStatusResponse), StatusCodes.Status200OK)]
    public IActionResult GetOtpStatus() => Ok(_authService.GetOtpStatus());
}
