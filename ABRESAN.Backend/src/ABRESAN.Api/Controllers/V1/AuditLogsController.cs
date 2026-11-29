using ABRESAN.Api.Common;
using ABRESAN.Application.DTOs;
using ABRESAN.Application.Services;
using ABRESAN.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ABRESAN.Api.Controllers.V1;

/// <summary>
/// Strictly read-only API for immutable Audit Logs.
/// POST/PUT/PATCH/DELETE endpoints are intentionally prohibited by security architecture.
/// </summary>
[ApiController]
[Route("api/v1/audit-logs")]
[Authorize]
[Produces("application/json")]
public sealed class AuditLogsController : ControllerBase
{
    private readonly AuditLogQueryService _auditLogQueryService;

    public AuditLogsController(AuditLogQueryService auditLogQueryService)
    {
        _auditLogQueryService = auditLogQueryService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<AuditLogDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Query(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] Guid? actorUserId = null,
        [FromQuery] string? actionType = null,
        [FromQuery] string? entityName = null,
        [FromQuery] bool? isSecurityEvent = null,
        [FromQuery] DateTimeOffset? fromUtc = null,
        [FromQuery] DateTimeOffset? toUtc = null,
        [FromQuery] bool sortDescending = true,
        CancellationToken ct = default)
    {
        var filter = new AuditLogFilterQuery(
            page,
            pageSize,
            actorUserId,
            actionType,
            entityName,
            isSecurityEvent,
            fromUtc,
            toUtc,
            sortDescending);

        var result = await _auditLogQueryService.QueryAsync(filter, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblemResult(result.Error);
    }
}
