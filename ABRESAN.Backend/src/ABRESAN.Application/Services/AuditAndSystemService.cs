using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Contracts;
using ABRESAN.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ABRESAN.Application.Services;

/// <summary>
/// Strictly read-only query service for immutable Audit Logs.
/// Update and Delete operations are intentionally omitted by architecture design.
/// </summary>
public sealed class AuditLogQueryService
{
    private readonly IAbresanDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public AuditLogQueryService(IAbresanDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<PagedResult<AuditLogDto>>> QueryAsync(AuditLogFilterQuery filter, CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<PagedResult<AuditLogDto>>(new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var page = filter.Page < 1 ? 1 : filter.Page;
        var pageSize = filter.PageSize is < 1 ? 25 : Math.Min(filter.PageSize, 100);

        var query = _db.AuditLogs.AsNoTracking().AsQueryable();

        if (_currentUser.HasPermission(SystemPermissions.AuditLogsReadAll))
        {
            // Full organization audit visibility (General Manager).
        }
        else if (_currentUser.HasPermission(SystemPermissions.AuditLogsReadUnit))
        {
            // Supervisor sees only audit events involving themselves or users in their own/supervised departments and workgroups.
            var supervisorEmployee = await _db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.UserId == _currentUser.UserId.Value, ct);

            var unitUserIds = new HashSet<Guid> { _currentUser.UserId.Value };

            if (supervisorEmployee is not null)
            {
                var departmentIds = new HashSet<Guid>();
                var workGroupIds = new HashSet<Guid>();

                if (supervisorEmployee.DepartmentId.HasValue)
                {
                    departmentIds.Add(supervisorEmployee.DepartmentId.Value);
                }

                if (supervisorEmployee.WorkGroupId.HasValue)
                {
                    workGroupIds.Add(supervisorEmployee.WorkGroupId.Value);
                }

                var supervisedDeptIds = await _db.Departments
                    .AsNoTracking()
                    .Where(d => d.SupervisorEmployeeId == supervisorEmployee.Id)
                    .Select(d => d.Id)
                    .ToListAsync(ct);
                foreach (var deptId in supervisedDeptIds)
                {
                    departmentIds.Add(deptId);
                }

                var supervisedGroupIds = await _db.WorkGroups
                    .AsNoTracking()
                    .Where(g => g.SupervisorEmployeeId == supervisorEmployee.Id)
                    .Select(g => g.Id)
                    .ToListAsync(ct);
                foreach (var groupId in supervisedGroupIds)
                {
                    workGroupIds.Add(groupId);
                }

                if (departmentIds.Count > 0 || workGroupIds.Count > 0)
                {
                    var scopedUsers = await _db.Employees
                        .AsNoTracking()
                        .Where(e => e.UserId.HasValue &&
                                    ((e.DepartmentId.HasValue && departmentIds.Contains(e.DepartmentId.Value)) ||
                                     (e.WorkGroupId.HasValue && workGroupIds.Contains(e.WorkGroupId.Value))))
                        .Select(e => e.UserId!.Value)
                        .ToListAsync(ct);

                    foreach (var uid in scopedUsers)
                    {
                        unitUserIds.Add(uid);
                    }
                }
            }

            query = query.Where(a => a.ActorUserId.HasValue && unitUserIds.Contains(a.ActorUserId.Value));
        }
        else
        {
            return Result.Failure<PagedResult<AuditLogDto>>(
                new Error("audit.forbidden", "شما مجوز مشاهده گزارش‌های ممیزی را ندارید.", ErrorType.Forbidden));
        }

        if (filter.ActorUserId.HasValue)
        {
            query = query.Where(a => a.ActorUserId == filter.ActorUserId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.ActionType))
        {
            var action = filter.ActionType.Trim();
            query = query.Where(a => a.ActionType == action);
        }

        if (!string.IsNullOrWhiteSpace(filter.EntityName))
        {
            var entity = filter.EntityName.Trim();
            query = query.Where(a => a.EntityName == entity);
        }

        if (filter.IsSecurityEvent.HasValue)
        {
            query = query.Where(a => a.IsSecurityEvent == filter.IsSecurityEvent.Value);
        }

        if (filter.FromUtc.HasValue)
        {
            query = query.Where(a => a.OccurredAtUtc >= filter.FromUtc.Value.ToUniversalTime());
        }

        if (filter.ToUtc.HasValue)
        {
            query = query.Where(a => a.OccurredAtUtc <= filter.ToUtc.Value.ToUniversalTime());
        }

        var totalCount = await query.CountAsync(ct);

        query = filter.SortDescending
            ? query.OrderByDescending(a => a.OccurredAtUtc)
            : query.OrderBy(a => a.OccurredAtUtc);

        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AuditLogDto(
                a.Id,
                a.ActorUserId,
                a.ActorUsername,
                a.ActorRolesSnapshot,
                a.ActionType,
                a.EntityName,
                a.RecordId,
                a.OldValuesJson,
                a.NewValuesJson,
                a.Reason,
                a.OccurredAtUtc,
                a.RequestId,
                a.CorrelationId,
                a.ClientIpAddress,
                a.HttpMethod,
                a.RequestPath,
                a.StatusCode,
                a.IsSecurityEvent))
            .ToListAsync(ct);

        return Result.Success(new PagedResult<AuditLogDto>(items, page, pageSize, totalCount));
    }
}

public sealed class SystemSettingService
{
    private const string RedactedMask = "********";

    private readonly IAbresanDbContext _db;
    private readonly IDateTimeProvider _clock;
    private readonly IAuditLogService _audit;
    private readonly ICurrentUserService _currentUser;

    public SystemSettingService(
        IAbresanDbContext db,
        IDateTimeProvider clock,
        IAuditLogService audit,
        ICurrentUserService currentUser)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<SystemSettingDto>> GetAllAsync(CancellationToken ct = default)
    {
        return await _db.SystemSettings
            .AsNoTracking()
            .OrderBy(s => s.Category)
            .ThenBy(s => s.Key)
            .Select(s => new SystemSettingDto(
                s.Id,
                s.Key,
                s.IsSecret ? RedactedMask : s.Value,
                s.ValueType,
                s.Category,
                s.Description,
                s.IsSecret,
                s.UpdatedAtUtc ?? s.CreatedAtUtc))
            .ToListAsync(ct);
    }

    public async Task<Result<SystemSettingDto>> UpsertAsync(UpsertSystemSettingRequest request, CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var key = request.Key.Trim();
        var existing = await _db.SystemSettings.FirstOrDefaultAsync(s => s.Key == key, ct);

        object? oldValues = null;
        if (existing is null)
        {
            existing = new SystemSetting
            {
                Key = key,
                Value = request.Value,
                ValueType = request.ValueType.Trim(),
                Category = request.Category.Trim(),
                Description = request.Description.Trim(),
                IsSecret = request.IsSecret,
                UpdatedByUserId = _currentUser.UserId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            _db.SystemSettings.Add(existing);
        }
        else
        {
            oldValues = new
            {
                existing.Key,
                Value = existing.IsSecret ? RedactedMask : existing.Value,
                existing.Category,
                existing.IsSecret
            };

            existing.Value = request.Value;
            existing.ValueType = request.ValueType.Trim();
            existing.Category = request.Category.Trim();
            existing.Description = request.Description.Trim();
            existing.IsSecret = request.IsSecret;
            existing.UpdatedByUserId = _currentUser.UserId;
            existing.UpdatedAtUtc = now;
        }

        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "SYSTEM_SETTING_UPSERTED",
            EntityName: nameof(SystemSetting),
            RecordId: existing.Key,
            OldValues: oldValues,
            NewValues: new
            {
                existing.Key,
                Value = existing.IsSecret ? RedactedMask : existing.Value,
                existing.Category,
                existing.IsSecret
            },
            Reason: request.Reason.Trim(),
            IsSecurityEvent: true,
            StatusCode: 200), ct);

        return Result.Success(new SystemSettingDto(
            existing.Id,
            existing.Key,
            existing.IsSecret ? RedactedMask : existing.Value,
            existing.ValueType,
            existing.Category,
            existing.Description,
            existing.IsSecret,
            existing.UpdatedAtUtc));
    }
}
