using ABRESAN.Api.Common;
using ABRESAN.Api.Security;
using ABRESAN.Application.DTOs;
using ABRESAN.Application.Services;
using ABRESAN.Domain.Common;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ABRESAN.Api.Controllers.V1;

[ApiController]
[Route("api/v1/users")]
[Authorize]
[Produces("application/json")]
public sealed class UsersController : ControllerBase
{
    private readonly UserManagementService _userService;
    private readonly AuthService _authService;

    public UsersController(UserManagementService userService, AuthService authService)
    {
        _userService = userService;
        _authService = authService;
    }

    [HttpGet]
    [RequirePermission(SystemPermissions.UsersRead)]
    [ProducesResponseType(typeof(PagedResult<UserSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUsers(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool sortDescending = true,
        CancellationToken ct = default)
    {
        var result = await _userService.GetUsersAsync(
            new PaginationQuery(page, pageSize, search, sortBy, sortDescending), ct);
        return Ok(result);
    }

    [HttpGet("{userId:guid}")]
    [RequirePermission(SystemPermissions.UsersRead)]
    [ProducesResponseType(typeof(UserDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetUserById(Guid userId, CancellationToken ct)
    {
        var result = await _userService.GetUserByIdAsync(userId, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPut("{userId:guid}/roles")]
    [RequirePermission(SystemPermissions.UsersAssignRoles)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateRoles(
        Guid userId,
        [FromBody] UpdateUserRolesRequest request,
        [FromServices] IValidator<UpdateUserRolesRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _userService.UpdateUserRolesAsync(userId, request, ct);
        return result.IsSuccess ? NoContent() : this.ToProblemResult(result.Error);
    }

    [HttpPut("{userId:guid}/status")]
    [RequirePermission(SystemPermissions.UsersManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ToggleStatus(
        Guid userId,
        [FromBody] ToggleUserStatusRequest request,
        [FromServices] IValidator<ToggleUserStatusRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _userService.ToggleUserStatusAsync(userId, request, ct);
        return result.IsSuccess ? NoContent() : this.ToProblemResult(result.Error);
    }

    [HttpPost("{userId:guid}/unlock")]
    [RequirePermission(SystemPermissions.UsersManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> UnlockUser(
        Guid userId,
        [FromQuery] string reason = "Manual unlock by administrator",
        CancellationToken ct = default)
    {
        var result = await _userService.UnlockUserAsync(userId, reason, ct);
        return result.IsSuccess ? NoContent() : this.ToProblemResult(result.Error);
    }

    [HttpPost("{userId:guid}/revoke-sessions")]
    [RequirePermission(SystemPermissions.SessionsManageAny)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RevokeUserSessions(
        Guid userId,
        [FromQuery] string reason = "Revoked by administrator",
        CancellationToken ct = default)
    {
        var result = await _authService.RevokeAllSessionsForUserAsync(userId, reason, ct);
        return result.IsSuccess ? NoContent() : this.ToProblemResult(result.Error);
    }
}
