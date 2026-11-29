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
[Route("api/v1/organization")]
[Authorize]
[Produces("application/json")]
public sealed class OrganizationController : ControllerBase
{
    private readonly OrganizationService _organizationService;

    public OrganizationController(OrganizationService organizationService)
    {
        _organizationService = organizationService;
    }

    [HttpGet("departments")]
    [RequirePermission(SystemPermissions.OrganizationRead)]
    [ProducesResponseType(typeof(IReadOnlyList<DepartmentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDepartments(CancellationToken ct)
        => Ok(await _organizationService.GetDepartmentsAsync(ct));

    [HttpPost("departments")]
    [RequirePermission(SystemPermissions.OrganizationManage)]
    [ProducesResponseType(typeof(DepartmentDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateDepartment(
        [FromBody] CreateDepartmentRequest request,
        [FromServices] IValidator<CreateDepartmentRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _organizationService.CreateDepartmentAsync(request, ct);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpGet("work-groups")]
    [RequirePermission(SystemPermissions.OrganizationRead)]
    [ProducesResponseType(typeof(IReadOnlyList<WorkGroupDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetWorkGroups([FromQuery] Guid? departmentId, CancellationToken ct)
        => Ok(await _organizationService.GetWorkGroupsAsync(departmentId, ct));

    [HttpPost("work-groups")]
    [RequirePermission(SystemPermissions.OrganizationManage)]
    [ProducesResponseType(typeof(WorkGroupDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateWorkGroup(
        [FromBody] CreateWorkGroupRequest request,
        [FromServices] IValidator<CreateWorkGroupRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _organizationService.CreateWorkGroupAsync(request, ct);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpGet("positions")]
    [RequirePermission(SystemPermissions.OrganizationRead)]
    [ProducesResponseType(typeof(IReadOnlyList<PositionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPositions([FromQuery] Guid? departmentId, CancellationToken ct)
        => Ok(await _organizationService.GetPositionsAsync(departmentId, ct));

    [HttpPost("positions")]
    [RequirePermission(SystemPermissions.OrganizationManage)]
    [ProducesResponseType(typeof(PositionDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreatePosition(
        [FromBody] CreatePositionRequest request,
        [FromServices] IValidator<CreatePositionRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _organizationService.CreatePositionAsync(request, ct);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpGet("invitations")]
    [RequirePermission(SystemPermissions.InvitationsRead)]
    [ProducesResponseType(typeof(PagedResult<InvitationSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetInvitations(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
        => Ok(await _organizationService.GetInvitationsAsync(new PaginationQuery(page, pageSize, search), ct));

    [HttpPost("invitations")]
    [RequirePermission(SystemPermissions.InvitationsCreate)]
    [ProducesResponseType(typeof(CreatedInvitationResponse), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateInvitation(
        [FromBody] CreateInvitationRequest request,
        [FromServices] IValidator<CreateInvitationRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _organizationService.CreateInvitationAsync(request, ct);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPost("invitations/{invitationId:guid}/revoke")]
    [RequirePermission(SystemPermissions.InvitationsRevoke)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RevokeInvitation(
        Guid invitationId,
        [FromQuery] string reason = "Revoked by HR/Management",
        CancellationToken ct = default)
    {
        var result = await _organizationService.RevokeInvitationAsync(invitationId, reason, ct);
        return result.IsSuccess ? NoContent() : this.ToProblemResult(result.Error);
    }
}
