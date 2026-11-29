using ABRESAN.Api.Common;
using ABRESAN.Api.Security;
using ABRESAN.Application.DTOs;
using ABRESAN.Application.Services;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Enums;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ABRESAN.Api.Controllers.V1;

[ApiController]
[Route("api/v1/employees")]
[Authorize]
[Produces("application/json")]
public sealed class EmployeesController : ControllerBase
{
    private readonly EmployeeService _employeeService;

    public EmployeesController(EmployeeService employeeService)
    {
        _employeeService = employeeService;
    }

    [HttpGet("me")]
    [RequirePermission(SystemPermissions.EmployeesReadSelf)]
    [ProducesResponseType(typeof(EmployeeDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyProfile(CancellationToken ct)
    {
        var result = await _employeeService.GetMyProfileAsync(ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<EmployeeSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetEmployees(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool sortDescending = true,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] EmploymentStatus? status = null,
        CancellationToken ct = default)
    {
        var result = await _employeeService.GetEmployeesAsync(
            new PaginationQuery(page, pageSize, search, sortBy, sortDescending),
            departmentId,
            status,
            ct);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpGet("{employeeId:guid}")]
    [ProducesResponseType(typeof(EmployeeDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetEmployeeById(Guid employeeId, CancellationToken ct)
    {
        var result = await _employeeService.GetEmployeeByIdAsync(employeeId, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPost]
    [RequirePermission(SystemPermissions.EmployeesCreate)]
    [ProducesResponseType(typeof(EmployeeDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateEmployee(
        [FromBody] CreateEmployeeRequest request,
        [FromServices] IValidator<CreateEmployeeRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _employeeService.CreateEmployeeAsync(request, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetEmployeeById), new { employeeId = result.Value!.Id }, result.Value)
            : this.ToProblemResult(result.Error);
    }

    [HttpPut("{employeeId:guid}")]
    [RequirePermission(SystemPermissions.EmployeesUpdate)]
    [ProducesResponseType(typeof(EmployeeDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateEmployee(
        Guid employeeId,
        [FromBody] UpdateEmployeeRequest request,
        [FromServices] IValidator<UpdateEmployeeRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _employeeService.UpdateEmployeeAsync(employeeId, request, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    /// <summary>
    /// Controlled employment termination: deactivates user account, revokes active sessions,
    /// records status history, and preserves all personnel & historical records.
    /// Hard DELETE endpoint intentionally does NOT exist.
    /// </summary>
    [HttpPost("{employeeId:guid}/terminate")]
    [RequirePermission(SystemPermissions.EmployeesTerminate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> TerminateEmployee(
        Guid employeeId,
        [FromBody] TerminateEmployeeRequest request,
        [FromServices] IValidator<TerminateEmployeeRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _employeeService.TerminateEmployeeAsync(employeeId, request, ct);
        return result.IsSuccess ? NoContent() : this.ToProblemResult(result.Error);
    }

    [HttpGet("{employeeId:guid}/status-history")]
    [ProducesResponseType(typeof(IReadOnlyList<EmployeeStatusHistoryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStatusHistory(Guid employeeId, CancellationToken ct)
    {
        var result = await _employeeService.GetStatusHistoryAsync(employeeId, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }
}
