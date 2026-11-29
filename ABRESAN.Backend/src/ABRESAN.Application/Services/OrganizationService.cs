using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Contracts;
using ABRESAN.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ABRESAN.Application.Services;

public sealed class OrganizationService
{
    private readonly IAbresanDbContext _db;
    private readonly IDateTimeProvider _clock;
    private readonly ITokenService _tokenService;
    private readonly IAuditLogService _audit;
    private readonly ICurrentUserService _currentUser;

    public OrganizationService(
        IAbresanDbContext db,
        IDateTimeProvider clock,
        ITokenService tokenService,
        IAuditLogService audit,
        ICurrentUserService currentUser)
    {
        _db = db;
        _clock = clock;
        _tokenService = tokenService;
        _audit = audit;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<DepartmentDto>> GetDepartmentsAsync(CancellationToken ct = default)
    {
        return await _db.Departments
            .AsNoTracking()
            .OrderBy(d => d.Code)
            .Select(d => new DepartmentDto(d.Id, d.Code, d.Name, d.ParentDepartmentId, d.SupervisorEmployeeId, d.IsActive))
            .ToListAsync(ct);
    }

    public async Task<Result<DepartmentDto>> CreateDepartmentAsync(CreateDepartmentRequest request, CancellationToken ct = default)
    {
        var code = request.Code.Trim().ToUpperInvariant();
        if (await _db.Departments.AnyAsync(d => d.Code == code, ct))
        {
            return Result.Failure<DepartmentDto>(new Error("department.code_exists", "کد واحد سازمانی تکراری است.", ErrorType.Conflict));
        }

        var entity = new Department
        {
            Code = code,
            Name = request.Name.Trim(),
            ParentDepartmentId = request.ParentDepartmentId,
            SupervisorEmployeeId = request.SupervisorEmployeeId,
            IsActive = true,
            CreatedAtUtc = _clock.UtcNow
        };

        _db.Departments.Add(entity);
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "DEPARTMENT_CREATED",
            EntityName: nameof(Department),
            RecordId: entity.Id.ToString(),
            NewValues: new { entity.Code, entity.Name },
            StatusCode: 201), ct);

        return Result.Success(new DepartmentDto(entity.Id, entity.Code, entity.Name, entity.ParentDepartmentId, entity.SupervisorEmployeeId, entity.IsActive));
    }

    public async Task<IReadOnlyList<WorkGroupDto>> GetWorkGroupsAsync(Guid? departmentId = null, CancellationToken ct = default)
    {
        var query = _db.WorkGroups.AsNoTracking().Include(w => w.Department).AsQueryable();
        if (departmentId.HasValue)
        {
            query = query.Where(w => w.DepartmentId == departmentId.Value);
        }

        return await query
            .OrderBy(w => w.Code)
            .Select(w => new WorkGroupDto(w.Id, w.Code, w.Name, w.DepartmentId, w.Department.Name, w.SupervisorEmployeeId, w.IsActive))
            .ToListAsync(ct);
    }

    public async Task<Result<WorkGroupDto>> CreateWorkGroupAsync(CreateWorkGroupRequest request, CancellationToken ct = default)
    {
        var code = request.Code.Trim().ToUpperInvariant();
        if (await _db.WorkGroups.AnyAsync(w => w.Code == code, ct))
        {
            return Result.Failure<WorkGroupDto>(new Error("workgroup.code_exists", "کد گروه کاری تکراری است.", ErrorType.Conflict));
        }

        var department = await _db.Departments.FirstOrDefaultAsync(d => d.Id == request.DepartmentId, ct);
        if (department is null)
        {
            return Result.Failure<WorkGroupDto>(new Error("department.not_found", "واحد سازمانی یافت نشد.", ErrorType.NotFound));
        }

        var entity = new WorkGroup
        {
            Code = code,
            Name = request.Name.Trim(),
            DepartmentId = department.Id,
            SupervisorEmployeeId = request.SupervisorEmployeeId,
            IsActive = true,
            CreatedAtUtc = _clock.UtcNow
        };

        _db.WorkGroups.Add(entity);
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "WORKGROUP_CREATED",
            EntityName: nameof(WorkGroup),
            RecordId: entity.Id.ToString(),
            NewValues: new { entity.Code, entity.Name, entity.DepartmentId },
            StatusCode: 201), ct);

        return Result.Success(new WorkGroupDto(entity.Id, entity.Code, entity.Name, department.Id, department.Name, entity.SupervisorEmployeeId, entity.IsActive));
    }

    public async Task<IReadOnlyList<PositionDto>> GetPositionsAsync(Guid? departmentId = null, CancellationToken ct = default)
    {
        var query = _db.Positions.AsNoTracking().Include(p => p.Department).AsQueryable();
        if (departmentId.HasValue)
        {
            query = query.Where(p => p.DepartmentId == departmentId.Value);
        }

        return await query
            .OrderBy(p => p.Code)
            .Select(p => new PositionDto(p.Id, p.Code, p.Title, p.DepartmentId, p.Department.Name, p.IsActive))
            .ToListAsync(ct);
    }

    public async Task<Result<PositionDto>> CreatePositionAsync(CreatePositionRequest request, CancellationToken ct = default)
    {
        var code = request.Code.Trim().ToUpperInvariant();
        if (await _db.Positions.AnyAsync(p => p.Code == code, ct))
        {
            return Result.Failure<PositionDto>(new Error("position.code_exists", "کد سمت سازمانی تکراری است.", ErrorType.Conflict));
        }

        var department = await _db.Departments.FirstOrDefaultAsync(d => d.Id == request.DepartmentId, ct);
        if (department is null)
        {
            return Result.Failure<PositionDto>(new Error("department.not_found", "واحد سازمانی یافت نشد.", ErrorType.NotFound));
        }

        var entity = new Position
        {
            Code = code,
            Title = request.Title.Trim(),
            DepartmentId = department.Id,
            IsActive = true,
            CreatedAtUtc = _clock.UtcNow
        };

        _db.Positions.Add(entity);
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "POSITION_CREATED",
            EntityName: nameof(Position),
            RecordId: entity.Id.ToString(),
            NewValues: new { entity.Code, entity.Title, entity.DepartmentId },
            StatusCode: 201), ct);

        return Result.Success(new PositionDto(entity.Id, entity.Code, entity.Title, department.Id, department.Name, entity.IsActive));
    }

    public async Task<Result<CreatedInvitationResponse>> CreateInvitationAsync(CreateInvitationRequest request, CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<CreatedInvitationResponse>(new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        // Only a General Manager may invite another General Manager (and still bounded by MaxGeneralManagers).
        if (request.TargetRoleCode == SystemRoles.GeneralManager && !_currentUser.HasRole(SystemRoles.GeneralManager))
        {
            return Result.Failure<CreatedInvitationResponse>(
                new Error("invitation.gm_only", "تنها مدیر کل می‌تواند دعوت‌نامه نقش مدیر کل صادر کند.", ErrorType.Forbidden));
        }

        if (!string.IsNullOrWhiteSpace(request.PersonnelCode))
        {
            var codeUpper = request.PersonnelCode.Trim().ToUpperInvariant();
            if (await _db.Employees.AnyAsync(e => e.PersonnelCode == codeUpper, ct))
            {
                return Result.Failure<CreatedInvitationResponse>(
                    new Error("employee.personnel_code_exists", "شماره پرسنلی واردشده قبلاً ثبت شده است.", ErrorType.Conflict));
            }
        }

        if (request.DepartmentId.HasValue && !await _db.Departments.AnyAsync(d => d.Id == request.DepartmentId.Value, ct))
        {
            return Result.Failure<CreatedInvitationResponse>(new Error("department.not_found", "واحد سازمانی انتخاب‌شده یافت نشد.", ErrorType.NotFound));
        }

        if (request.WorkGroupId.HasValue && !await _db.WorkGroups.AnyAsync(w => w.Id == request.WorkGroupId.Value, ct))
        {
            return Result.Failure<CreatedInvitationResponse>(new Error("workgroup.not_found", "گروه کاری انتخاب‌شده یافت نشد.", ErrorType.NotFound));
        }

        if (request.PositionId.HasValue && !await _db.Positions.AnyAsync(p => p.Id == request.PositionId.Value, ct))
        {
            return Result.Failure<CreatedInvitationResponse>(new Error("position.not_found", "سمت سازمانی انتخاب‌شده یافت نشد.", ErrorType.NotFound));
        }

        var now = _clock.UtcNow;
        var plaintextCode = _tokenService.GenerateSecureCode(18);
        var codeHash = _tokenService.ComputeSha256Hash(plaintextCode);

        var invitation = new Invitation
        {
            CodeHash = codeHash,
            MobileNumber = NormalizePhone(request.MobileNumber),
            PersonnelCode = request.PersonnelCode?.Trim().ToUpperInvariant(),
            TargetRoleCode = request.TargetRoleCode,
            DepartmentId = request.DepartmentId,
            WorkGroupId = request.WorkGroupId,
            PositionId = request.PositionId,
            ExpiresAtUtc = now.AddHours(request.ExpiresInHours),
            CreatedByUserId = _currentUser.UserId.Value,
            CreatedAtUtc = now
        };

        _db.Invitations.Add(invitation);
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "INVITATION_CREATED",
            EntityName: nameof(Invitation),
            RecordId: invitation.Id.ToString(),
            NewValues: new { invitation.MobileNumber, invitation.PersonnelCode, invitation.TargetRoleCode, invitation.ExpiresAtUtc },
            IsSecurityEvent: true,
            StatusCode: 201), ct);

        return Result.Success(new CreatedInvitationResponse(
            invitation.Id,
            plaintextCode,
            invitation.MobileNumber,
            invitation.PersonnelCode,
            invitation.TargetRoleCode,
            invitation.ExpiresAtUtc));
    }

    public async Task<PagedResult<InvitationSummaryDto>> GetInvitationsAsync(PaginationQuery query, CancellationToken ct = default)
    {
        var baseQuery = _db.Invitations.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            baseQuery = baseQuery.Where(i =>
                i.MobileNumber.Contains(term) ||
                (i.PersonnelCode != null && i.PersonnelCode.Contains(term)));
        }

        var totalCount = await baseQuery.CountAsync(ct);
        var items = await baseQuery
            .OrderByDescending(i => i.CreatedAtUtc)
            .Skip((query.NormalizedPage - 1) * query.NormalizedPageSize)
            .Take(query.NormalizedPageSize)
            .Select(i => new InvitationSummaryDto(
                i.Id,
                i.MobileNumber,
                i.PersonnelCode,
                i.TargetRoleCode,
                i.DepartmentId,
                i.WorkGroupId,
                i.PositionId,
                i.ExpiresAtUtc,
                i.UsedAtUtc,
                i.IsRevoked,
                i.CreatedAtUtc))
            .ToListAsync(ct);

        return new PagedResult<InvitationSummaryDto>(items, query.NormalizedPage, query.NormalizedPageSize, totalCount);
    }

    public async Task<Result> RevokeInvitationAsync(Guid invitationId, string reason, CancellationToken ct = default)
    {
        var invitation = await _db.Invitations.FirstOrDefaultAsync(i => i.Id == invitationId, ct);
        if (invitation is null)
        {
            return Result.Failure(new Error("invitation.not_found", "دعوت‌نامه یافت نشد.", ErrorType.NotFound));
        }

        invitation.IsRevoked = true;
        invitation.UpdatedAtUtc = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "INVITATION_REVOKED",
            EntityName: nameof(Invitation),
            RecordId: invitation.Id.ToString(),
            Reason: reason,
            IsSecurityEvent: true,
            StatusCode: 204), ct);

        return Result.Success();
    }

    private static string NormalizePhone(string phone)
    {
        var cleaned = phone.Trim().Replace(" ", "").Replace("-", "");
        if (cleaned.StartsWith("+98", StringComparison.Ordinal))
        {
            return "0" + cleaned[3..];
        }

        return cleaned;
    }
}
