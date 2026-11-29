using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Contracts;
using ABRESAN.Domain.Entities;
using ABRESAN.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace ABRESAN.Application.Services;

public sealed class EmployeeService
{
    private readonly IAbresanDbContext _db;
    private readonly IDateTimeProvider _clock;
    private readonly IAuditLogService _audit;
    private readonly ICurrentUserService _currentUser;
    private readonly IPersonnelCodeGenerator _personnelCodeGenerator;

    public EmployeeService(
        IAbresanDbContext db,
        IDateTimeProvider clock,
        IAuditLogService audit,
        ICurrentUserService currentUser,
        IPersonnelCodeGenerator personnelCodeGenerator)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _currentUser = currentUser;
        _personnelCodeGenerator = personnelCodeGenerator;
    }

    public async Task<Result<EmployeeDetailDto>> GetMyProfileAsync(CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<EmployeeDetailDto>(new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var employee = await QueryEmployeeDetails()
            .FirstOrDefaultAsync(e => e.UserId == _currentUser.UserId.Value, ct);

        if (employee is null)
        {
            return Result.Failure<EmployeeDetailDto>(new Error("employee.not_found", "پرونده پرسنلی برای حساب شما یافت نشد.", ErrorType.NotFound));
        }

        return Result.Success(MapDetail(employee));
    }

    public async Task<Result<PagedResult<EmployeeSummaryDto>>> GetEmployeesAsync(
        PaginationQuery query,
        Guid? departmentId = null,
        EmploymentStatus? status = null,
        CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<PagedResult<EmployeeSummaryDto>>(new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var baseQuery = _db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .Include(e => e.WorkGroup)
            .Include(e => e.Position)
            .AsQueryable();

        // Enforce strict server-side scoping based on permissions and organizational unit.
        if (_currentUser.HasPermission(SystemPermissions.EmployeesReadAll))
        {
            // GeneralManager, HumanResources, and Accounting (read-only) can view all employees.
        }
        else if (_currentUser.HasPermission(SystemPermissions.EmployeesReadDepartment))
        {
            var supervisorScope = await ResolveSupervisorScopeAsync(_currentUser.UserId.Value, ct);
            baseQuery = baseQuery.Where(e =>
                e.UserId == _currentUser.UserId.Value ||
                (e.DepartmentId.HasValue && supervisorScope.DepartmentIds.Contains(e.DepartmentId.Value)) ||
                (e.WorkGroupId.HasValue && supervisorScope.WorkGroupIds.Contains(e.WorkGroupId.Value)));
        }
        else if (_currentUser.HasPermission(SystemPermissions.EmployeesReadSelf))
        {
            baseQuery = baseQuery.Where(e => e.UserId == _currentUser.UserId.Value);
        }
        else
        {
            return Result.Failure<PagedResult<EmployeeSummaryDto>>(
                new Error("employee.forbidden", "مجوز مشاهده فهرست کارکنان را ندارید.", ErrorType.Forbidden));
        }

        if (departmentId.HasValue)
        {
            baseQuery = baseQuery.Where(e => e.DepartmentId == departmentId.Value);
        }

        if (status.HasValue)
        {
            baseQuery = baseQuery.Where(e => e.Status == status.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            baseQuery = baseQuery.Where(e =>
                e.PersonnelCode.Contains(term) ||
                e.FirstName.Contains(term) ||
                e.LastName.Contains(term) ||
                e.MobileNumber.Contains(term));
        }

        var totalCount = await baseQuery.CountAsync(ct);

        baseQuery = (query.SortBy?.ToLowerInvariant(), query.SortDescending) switch
        {
            ("personnelcode", true) => baseQuery.OrderByDescending(e => e.PersonnelCode),
            ("personnelcode", false) => baseQuery.OrderBy(e => e.PersonnelCode),
            ("lastname", true) => baseQuery.OrderByDescending(e => e.LastName),
            ("lastname", false) => baseQuery.OrderBy(e => e.LastName),
            (_, false) => baseQuery.OrderBy(e => e.CreatedAtUtc),
            _ => baseQuery.OrderByDescending(e => e.CreatedAtUtc)
        };

        var items = await baseQuery
            .Skip((query.NormalizedPage - 1) * query.NormalizedPageSize)
            .Take(query.NormalizedPageSize)
            .Select(e => new EmployeeSummaryDto(
                e.Id,
                e.PersonnelCode,
                e.UserId,
                e.FirstName,
                e.LastName,
                e.MobileNumber,
                e.DepartmentId,
                e.Department != null ? e.Department.Name : null,
                e.WorkGroupId,
                e.WorkGroup != null ? e.WorkGroup.Name : null,
                e.PositionId,
                e.Position != null ? e.Position.Title : null,
                e.Status,
                e.HireDateUtc,
                e.TerminationDateUtc))
            .ToListAsync(ct);

        return Result.Success(new PagedResult<EmployeeSummaryDto>(items, query.NormalizedPage, query.NormalizedPageSize, totalCount));
    }

    public async Task<Result<EmployeeDetailDto>> GetEmployeeByIdAsync(Guid employeeId, CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<EmployeeDetailDto>(new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var employee = await QueryEmployeeDetails().FirstOrDefaultAsync(e => e.Id == employeeId, ct);
        if (employee is null)
        {
            return Result.Failure<EmployeeDetailDto>(new Error("employee.not_found", "پرونده پرسنلی یافت نشد.", ErrorType.NotFound));
        }

        var isOwnRecord = employee.UserId == _currentUser.UserId.Value;
        if (!isOwnRecord && !_currentUser.HasPermission(SystemPermissions.EmployeesReadAll))
        {
            if (_currentUser.HasPermission(SystemPermissions.EmployeesReadDepartment))
            {
                var scope = await ResolveSupervisorScopeAsync(_currentUser.UserId.Value, ct);
                var inUnit =
                    (employee.DepartmentId.HasValue && scope.DepartmentIds.Contains(employee.DepartmentId.Value)) ||
                    (employee.WorkGroupId.HasValue && scope.WorkGroupIds.Contains(employee.WorkGroupId.Value));

                if (!inUnit)
                {
                    return Result.Failure<EmployeeDetailDto>(
                        new Error("employee.forbidden_unit", "سرپرست فقط مجاز به مشاهده کارکنان واحد یا گروه کاری خود است.", ErrorType.Forbidden));
                }
            }
            else
            {
                return Result.Failure<EmployeeDetailDto>(
                    new Error("employee.forbidden_self_only", "دسترسی به پرونده پرسنلی سایر کارکنان مجاز نیست.", ErrorType.Forbidden));
            }
        }

        return Result.Success(MapDetail(employee));
    }

    public async Task<Result<EmployeeDetailDto>> CreateEmployeeAsync(CreateEmployeeRequest request, CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var personnelCode = string.IsNullOrWhiteSpace(request.PersonnelCode)
            ? await _personnelCodeGenerator.GenerateNextAsync(ct)
            : request.PersonnelCode.Trim().ToUpperInvariant();

        if (await _db.Employees.AnyAsync(e => e.PersonnelCode == personnelCode, ct))
        {
            return Result.Failure<EmployeeDetailDto>(
                new Error("employee.personnel_code_exists", $"شماره پرسنلی '{personnelCode}' قبلاً ثبت شده است.", ErrorType.Conflict));
        }

        if (request.ExistingUserId.HasValue)
        {
            var userExists = await _db.Users.AnyAsync(u => u.Id == request.ExistingUserId.Value, ct);
            if (!userExists)
            {
                return Result.Failure<EmployeeDetailDto>(new Error("user.not_found", "کاربر انتخاب‌شده یافت نشد.", ErrorType.NotFound));
            }

            var userAlreadyLinked = await _db.Employees.AnyAsync(e => e.UserId == request.ExistingUserId.Value, ct);
            if (userAlreadyLinked)
            {
                return Result.Failure<EmployeeDetailDto>(new Error("employee.user_already_linked", "این حساب کاربری قبلاً به پرونده پرسنلی دیگری متصل شده است.", ErrorType.Conflict));
            }
        }

        var orgCheck = await ValidateOrganizationReferencesAsync(request.DepartmentId, request.WorkGroupId, request.PositionId, ct);
        if (orgCheck.IsFailure)
        {
            return Result.Failure<EmployeeDetailDto>(orgCheck.Error);
        }

        var employee = new Employee
        {
            PersonnelCode = personnelCode,
            UserId = request.ExistingUserId,
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            NationalCode = request.NationalCode?.Trim(),
            MobileNumber = NormalizePhone(request.MobileNumber),
            DepartmentId = request.DepartmentId,
            WorkGroupId = request.WorkGroupId,
            PositionId = request.PositionId,
            HireDateUtc = request.HireDateUtc?.ToUniversalTime() ?? now,
            Status = EmploymentStatus.Active,
            CreatedAtUtc = now
        };

        _db.Employees.Add(employee);
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "EMPLOYEE_CREATED",
            EntityName: nameof(Employee),
            RecordId: employee.Id.ToString(),
            NewValues: new { employee.PersonnelCode, employee.FirstName, employee.LastName, employee.DepartmentId, employee.WorkGroupId },
            StatusCode: 201), ct);

        var loaded = await QueryEmployeeDetails().FirstAsync(e => e.Id == employee.Id, ct);
        return Result.Success(MapDetail(loaded));
    }

    public async Task<Result<EmployeeDetailDto>> UpdateEmployeeAsync(Guid employeeId, UpdateEmployeeRequest request, CancellationToken ct = default)
    {
        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId, ct);
        if (employee is null)
        {
            return Result.Failure<EmployeeDetailDto>(new Error("employee.not_found", "پرونده پرسنلی یافت نشد.", ErrorType.NotFound));
        }

        var orgCheck = await ValidateOrganizationReferencesAsync(request.DepartmentId, request.WorkGroupId, request.PositionId, ct);
        if (orgCheck.IsFailure)
        {
            return Result.Failure<EmployeeDetailDto>(orgCheck.Error);
        }

        var oldValues = new
        {
            employee.FirstName,
            employee.LastName,
            employee.MobileNumber,
            employee.DepartmentId,
            employee.WorkGroupId,
            employee.PositionId
        };

        employee.FirstName = request.FirstName.Trim();
        employee.LastName = request.LastName.Trim();
        employee.NationalCode = request.NationalCode?.Trim();
        employee.MobileNumber = NormalizePhone(request.MobileNumber);
        employee.DepartmentId = request.DepartmentId;
        employee.WorkGroupId = request.WorkGroupId;
        employee.PositionId = request.PositionId;
        employee.UpdatedAtUtc = _clock.UtcNow;

        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "EMPLOYEE_UPDATED",
            EntityName: nameof(Employee),
            RecordId: employee.Id.ToString(),
            OldValues: oldValues,
            NewValues: new
            {
                employee.FirstName,
                employee.LastName,
                employee.MobileNumber,
                employee.DepartmentId,
                employee.WorkGroupId,
                employee.PositionId
            },
            Reason: request.Reason.Trim(),
            StatusCode: 200), ct);

        var loaded = await QueryEmployeeDetails().FirstAsync(e => e.Id == employee.Id, ct);
        return Result.Success(MapDetail(loaded));
    }

    /// <summary>
    /// Terminates employment without hard-deleting personnel records or historical audit/attendance trails.
    /// Deactivates the linked user account and revokes all active sessions.
    /// </summary>
    public async Task<Result> TerminateEmployeeAsync(Guid employeeId, TerminateEmployeeRequest request, CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure(new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        EmploymentStatus? previousStatusSnapshot = null;
        DateTime? terminationDateSnapshot = null;
        bool accountDeactivatedSnapshot = false;

        var txResult = await _db.ExecuteInTransactionAsync(async innerCt =>
        {
            var employee = await _db.Employees
                .Include(e => e.User)
                    .ThenInclude(u => u!.UserRoles)
                        .ThenInclude(ur => ur.Role)
                .FirstOrDefaultAsync(e => e.Id == employeeId, innerCt);

            if (employee is null)
            {
                return Result.Failure(new Error("employee.not_found", "پرونده پرسنلی یافت نشد.", ErrorType.NotFound));
            }

            if (employee.Status == EmploymentStatus.Terminated)
            {
                return Result.Failure(new Error("employee.already_terminated", "قطع همکاری این کارمند قبلاً ثبت شده است.", ErrorType.Conflict));
            }

            if (employee.UserId.HasValue && employee.UserId.Value == _currentUser.UserId.Value)
            {
                return Result.Failure(new Error("employee.self_terminate_blocked", "کاربر نمی‌تواند قطع همکاری حساب خود را ثبت کند.", ErrorType.Conflict));
            }

            var targetIsGm = employee.User?.UserRoles.Any(ur => ur.Role.Code == SystemRoles.GeneralManager) == true;
            if (targetIsGm && !_currentUser.HasRole(SystemRoles.GeneralManager))
            {
                return Result.Failure(new Error("employee.gm_terminate_forbidden", "تنها مدیر کل مجاز به ثبت قطع همکاری برای حساب مدیر کل است.", ErrorType.Forbidden));
            }

            if (targetIsGm && employee.User!.IsActive)
            {
                var activeGmCount = await _db.UserRoles.CountAsync(
                    ur => ur.Role.Code == SystemRoles.GeneralManager && ur.User.IsActive, innerCt);

                if (activeGmCount <= 1)
                {
                    return Result.Failure(new Error("employee.last_gm_protected", "نمی‌توان آخرین مدیر کل فعال سامانه را قطع همکاری کرد.", ErrorType.Conflict));
                }
            }

            var now = _clock.UtcNow;
            var previousStatus = employee.Status;

            employee.Status = EmploymentStatus.Terminated;
            employee.TerminationDateUtc = request.EffectiveAtUtc?.ToUniversalTime() ?? now;
            employee.TerminationReason = request.Reason.Trim();
            employee.IsArchived = true;
            employee.UpdatedAtUtc = now;

            _db.EmployeeStatusHistories.Add(new EmployeeStatusHistory
            {
                EmployeeId = employee.Id,
                PreviousStatus = previousStatus,
                NewStatus = EmploymentStatus.Terminated,
                Reason = request.Reason.Trim(),
                ChangedByUserId = _currentUser.UserId.Value,
                ChangedAtUtc = now,
                CreatedAtUtc = now
            });

            if (employee.User is not null)
            {
                employee.User.IsActive = false;
                employee.User.SecurityStamp = Guid.NewGuid().ToString("N");
                employee.User.UpdatedAtUtc = now;

                var activeTokens = await _db.RefreshTokens
                    .Where(rt => rt.UserId == employee.User.Id && rt.RevokedAtUtc == null)
                    .ToListAsync(innerCt);

                foreach (var token in activeTokens)
                {
                    token.RevokedAtUtc = now;
                    token.RevokedByUserId = _currentUser.UserId;
                    token.RevocationReason = $"Employment terminated: {request.Reason.Trim()}";
                    token.UpdatedAtUtc = now;
                }
            }

            await _db.SaveChangesAsync(innerCt);

            previousStatusSnapshot = previousStatus;
            terminationDateSnapshot = employee.TerminationDateUtc;
            accountDeactivatedSnapshot = employee.User is not null;

            return Result.Success();
        }, ct);

        if (txResult.IsSuccess && previousStatusSnapshot.HasValue)
        {
            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "EMPLOYEE_TERMINATED",
                EntityName: nameof(Employee),
                RecordId: employeeId.ToString(),
                OldValues: new { Status = previousStatusSnapshot.Value.ToString() },
                NewValues: new
                {
                    Status = EmploymentStatus.Terminated.ToString(),
                    TerminationDateUtc = terminationDateSnapshot,
                    AccountDeactivated = accountDeactivatedSnapshot,
                    RecordsPreserved = true
                },
                Reason: request.Reason.Trim(),
                IsSecurityEvent: true,
                StatusCode: 204), ct);
        }

        return txResult;
    }

    public async Task<Result<IReadOnlyList<EmployeeStatusHistoryDto>>> GetStatusHistoryAsync(Guid employeeId, CancellationToken ct = default)
    {
        // Reuse exact access check from GetEmployeeByIdAsync.
        var accessCheck = await GetEmployeeByIdAsync(employeeId, ct);
        if (accessCheck.IsFailure)
        {
            return Result.Failure<IReadOnlyList<EmployeeStatusHistoryDto>>(accessCheck.Error);
        }

        var history = await _db.EmployeeStatusHistories
            .AsNoTracking()
            .Where(h => h.EmployeeId == employeeId)
            .OrderByDescending(h => h.ChangedAtUtc)
            .Select(h => new EmployeeStatusHistoryDto(
                h.Id,
                h.PreviousStatus,
                h.NewStatus,
                h.Reason,
                h.ChangedByUserId,
                h.ChangedAtUtc))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<EmployeeStatusHistoryDto>>(history);
    }

    private IQueryable<Employee> QueryEmployeeDetails()
    {
        return _db.Employees
            .AsNoTracking()
            .Include(e => e.User)
            .Include(e => e.Department)
            .Include(e => e.WorkGroup)
            .Include(e => e.Position);
    }

    private async Task<(HashSet<Guid> DepartmentIds, HashSet<Guid> WorkGroupIds)> ResolveSupervisorScopeAsync(Guid userId, CancellationToken ct)
    {
        var supervisorEmployee = await _db.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.UserId == userId, ct);

        var departmentIds = new HashSet<Guid>();
        var workGroupIds = new HashSet<Guid>();

        if (supervisorEmployee is null)
        {
            return (departmentIds, workGroupIds);
        }

        if (supervisorEmployee.DepartmentId.HasValue)
        {
            departmentIds.Add(supervisorEmployee.DepartmentId.Value);
        }

        if (supervisorEmployee.WorkGroupId.HasValue)
        {
            workGroupIds.Add(supervisorEmployee.WorkGroupId.Value);
        }

        var supervisedDepts = await _db.Departments
            .AsNoTracking()
            .Where(d => d.SupervisorEmployeeId == supervisorEmployee.Id)
            .Select(d => d.Id)
            .ToListAsync(ct);

        foreach (var id in supervisedDepts)
        {
            departmentIds.Add(id);
        }

        var supervisedGroups = await _db.WorkGroups
            .AsNoTracking()
            .Where(g => g.SupervisorEmployeeId == supervisorEmployee.Id)
            .Select(g => g.Id)
            .ToListAsync(ct);

        foreach (var id in supervisedGroups)
        {
            workGroupIds.Add(id);
        }

        return (departmentIds, workGroupIds);
    }

    private static EmployeeDetailDto MapDetail(Employee e) => new(
        e.Id,
        e.PersonnelCode,
        e.UserId,
        e.User?.Username,
        e.FirstName,
        e.LastName,
        e.NationalCode,
        e.MobileNumber,
        e.DepartmentId,
        e.Department?.Name,
        e.WorkGroupId,
        e.WorkGroup?.Name,
        e.PositionId,
        e.Position?.Title,
        e.Status,
        e.HireDateUtc,
        e.TerminationDateUtc,
        e.TerminationReason,
        e.IsArchived,
        e.CreatedAtUtc,
        e.UpdatedAtUtc);

    private async Task<Result> ValidateOrganizationReferencesAsync(
        Guid? departmentId,
        Guid? workGroupId,
        Guid? positionId,
        CancellationToken ct)
    {
        if (departmentId.HasValue && !await _db.Departments.AnyAsync(d => d.Id == departmentId.Value, ct))
        {
            return Result.Failure(new Error("department.not_found", "واحد سازمانی انتخاب‌شده یافت نشد.", ErrorType.NotFound));
        }

        if (workGroupId.HasValue && !await _db.WorkGroups.AnyAsync(w => w.Id == workGroupId.Value, ct))
        {
            return Result.Failure(new Error("workgroup.not_found", "گروه کاری انتخاب‌شده یافت نشد.", ErrorType.NotFound));
        }

        if (positionId.HasValue && !await _db.Positions.AnyAsync(p => p.Id == positionId.Value, ct))
        {
            return Result.Failure(new Error("position.not_found", "سمت سازمانی انتخاب‌شده یافت نشد.", ErrorType.NotFound));
        }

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
