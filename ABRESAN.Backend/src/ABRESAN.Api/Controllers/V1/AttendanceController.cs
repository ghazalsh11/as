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

/// <summary>
/// Operational Attendance Module API (v1).
/// Direct PUT / PATCH / DELETE on attendance records are intentionally NOT exposed;
/// all state changes must go through controlled punch, sync, correction, or managerial approval workflows.
/// </summary>
[ApiController]
[Route("api/v1/attendance")]
[Authorize]
[Produces("application/json")]
public sealed class AttendanceController : ControllerBase
{
    private readonly AttendanceService _attendanceService;

    public AttendanceController(AttendanceService attendanceService)
    {
        _attendanceService = attendanceService;
    }

    [HttpPost("check-in")]
    [RequirePermission(SystemPermissions.AttendanceCheckInOut)]
    [ProducesResponseType(typeof(AttendancePunchResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(AttendancePunchResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CheckIn(
        [FromBody] AttendancePunchRequest request,
        [FromServices] IValidator<AttendancePunchRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _attendanceService.CheckInAsync(request, ct);
        if (result.IsFailure)
        {
            return this.ToProblemResult(result.Error);
        }

        return result.Value!.IsDuplicateReplay
            ? Ok(result.Value)
            : CreatedAtAction(nameof(GetRecordById), new { recordId = result.Value.AttendanceRecordId }, result.Value);
    }

    [HttpPost("check-out")]
    [RequirePermission(SystemPermissions.AttendanceCheckInOut)]
    [ProducesResponseType(typeof(AttendancePunchResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CheckOut(
        [FromBody] AttendancePunchRequest request,
        [FromServices] IValidator<AttendancePunchRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _attendanceService.CheckOutAsync(request, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPost("offline-sync")]
    [RequirePermission(SystemPermissions.AttendanceCheckInOut)]
    [ProducesResponseType(typeof(OfflineAttendanceSyncResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> SyncOfflineEvents(
        [FromBody] OfflineAttendanceSyncRequest request,
        [FromServices] IValidator<OfflineAttendanceSyncRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _attendanceService.SyncOfflineEventsAsync(request, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpGet("me")]
    [RequirePermission(SystemPermissions.AttendanceReadSelf)]
    [ProducesResponseType(typeof(PagedResult<AttendanceRecordSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyAttendance(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] bool sortDescending = true,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] AttendanceRecordStatus? status = null,
        CancellationToken ct = default)
    {
        var result = await _attendanceService.GetMyAttendanceAsync(
            new PaginationQuery(page, pageSize, null, null, sortDescending),
            fromDate,
            toDate,
            status,
            ct);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<AttendanceRecordSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetAttendanceRecords(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] bool sortDescending = true,
        [FromQuery] Guid? employeeId = null,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] AttendanceRecordStatus? status = null,
        CancellationToken ct = default)
    {
        var result = await _attendanceService.GetAttendanceRecordsAsync(
            new PaginationQuery(page, pageSize, null, null, sortDescending),
            employeeId,
            departmentId,
            fromDate,
            toDate,
            status,
            ct);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpGet("{recordId:guid}")]
    [ProducesResponseType(typeof(AttendanceRecordDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRecordById(Guid recordId, CancellationToken ct)
    {
        var result = await _attendanceService.GetAttendanceRecordByIdAsync(recordId, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpGet("incomplete")]
    [ProducesResponseType(typeof(PagedResult<AttendanceRecordSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetIncompleteAttendance(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] bool sortDescending = true,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        CancellationToken ct = default)
    {
        var result = await _attendanceService.GetIncompleteAttendanceAsync(
            new PaginationQuery(page, pageSize, null, null, sortDescending),
            departmentId,
            fromDate,
            toDate,
            ct);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPost("{recordId:guid}/resolve-incomplete")]
    [RequirePermission(SystemPermissions.AttendanceApprove)]
    [ProducesResponseType(typeof(AttendanceRecordDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ResolveIncompleteAttendance(
        Guid recordId,
        [FromBody] ResolveIncompleteAttendanceRequest request,
        [FromServices] IValidator<ResolveIncompleteAttendanceRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _attendanceService.ResolveIncompleteAttendanceAsync(recordId, request, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPost("corrections")]
    [RequirePermission(SystemPermissions.AttendanceRequestCorrection)]
    [ProducesResponseType(typeof(AttendanceCorrectionRequestDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateCorrectionRequest(
        [FromBody] CreateAttendanceCorrectionRequest request,
        [FromServices] IValidator<CreateAttendanceCorrectionRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _attendanceService.CreateCorrectionRequestAsync(request, ct);
        return result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : this.ToProblemResult(result.Error);
    }

    [HttpGet("corrections")]
    [ProducesResponseType(typeof(PagedResult<AttendanceCorrectionRequestDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetCorrectionRequests(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] AttendanceCorrectionStatus? status = null,
        [FromQuery] Guid? employeeId = null,
        CancellationToken ct = default)
    {
        var result = await _attendanceService.GetCorrectionRequestsAsync(
            new PaginationQuery(page, pageSize),
            status,
            employeeId,
            ct);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPost("corrections/{correctionRequestId:guid}/review")]
    [RequirePermission(SystemPermissions.AttendanceApprove)]
    [ProducesResponseType(typeof(AttendanceCorrectionRequestDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ReviewCorrectionRequest(
        Guid correctionRequestId,
        [FromBody] AttendanceDecisionRequest request,
        [FromServices] IValidator<AttendanceDecisionRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _attendanceService.ReviewCorrectionRequestAsync(correctionRequestId, request, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPost("temporary")]
    [RequirePermission(SystemPermissions.AttendanceRegisterTemporary)]
    [ProducesResponseType(typeof(AttendanceRecordDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> RegisterTemporaryAttendance(
        [FromBody] SupervisorTemporaryAttendanceRequest request,
        [FromServices] IValidator<SupervisorTemporaryAttendanceRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _attendanceService.RegisterTemporaryAttendanceAsync(request, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetRecordById), new { recordId = result.Value!.Id }, result.Value)
            : this.ToProblemResult(result.Error);
    }

    [HttpPost("temporary/{recordId:guid}/review")]
    [RequirePermission(SystemPermissions.AttendanceApprove)]
    [ProducesResponseType(typeof(AttendanceRecordDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ReviewTemporaryAttendance(
        Guid recordId,
        [FromBody] AttendanceDecisionRequest request,
        [FromServices] IValidator<AttendanceDecisionRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _attendanceService.ReviewTemporaryAttendanceAsync(recordId, request, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpGet("devices")]
    [RequirePermission(SystemPermissions.AttendanceDevicesManage)]
    [ProducesResponseType(typeof(IReadOnlyList<AttendanceDeviceDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDevices(CancellationToken ct)
    {
        var result = await _attendanceService.GetDevicesAsync(ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }

    [HttpPost("devices")]
    [RequirePermission(SystemPermissions.AttendanceDevicesManage)]
    [ProducesResponseType(typeof(AttendanceDeviceDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RegisterDevice(
        [FromBody] RegisterAttendanceDeviceRequest request,
        [FromServices] IValidator<RegisterAttendanceDeviceRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _attendanceService.RegisterDeviceAsync(request, ct);
        return result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : this.ToProblemResult(result.Error);
    }

    [HttpPost("devices/{deviceId:guid}/revoke")]
    [RequirePermission(SystemPermissions.AttendanceDevicesManage)]
    [ProducesResponseType(typeof(AttendanceDeviceDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeDevice(
        Guid deviceId,
        [FromBody] RevokeAttendanceDeviceRequest request,
        [FromServices] IValidator<RevokeAttendanceDeviceRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return this.ToValidationProblemResult(validation);
        }

        var result = await _attendanceService.RevokeDeviceAsync(deviceId, request, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }
}
