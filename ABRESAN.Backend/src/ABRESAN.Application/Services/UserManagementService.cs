using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Contracts;
using ABRESAN.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ABRESAN.Application.Services;

public sealed class UserManagementService
{
    private readonly IAbresanDbContext _db;
    private readonly IDateTimeProvider _clock;
    private readonly IAuditLogService _audit;
    private readonly ICurrentUserService _currentUser;

    public UserManagementService(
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

    public async Task<PagedResult<UserSummaryDto>> GetUsersAsync(PaginationQuery query, CancellationToken ct = default)
    {
        var baseQuery = _db.Users
            .AsNoTracking()
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToUpperInvariant();
            baseQuery = baseQuery.Where(u =>
                u.NormalizedUsername.Contains(term) ||
                u.PhoneNumber.Contains(term));
        }

        var totalCount = await baseQuery.CountAsync(ct);

        baseQuery = (query.SortBy?.ToLowerInvariant(), query.SortDescending) switch
        {
            ("username", true) => baseQuery.OrderByDescending(u => u.Username),
            ("username", false) => baseQuery.OrderBy(u => u.Username),
            ("lastlogin", true) => baseQuery.OrderByDescending(u => u.LastLoginAtUtc),
            ("lastlogin", false) => baseQuery.OrderBy(u => u.LastLoginAtUtc),
            (_, false) => baseQuery.OrderBy(u => u.CreatedAtUtc),
            _ => baseQuery.OrderByDescending(u => u.CreatedAtUtc)
        };

        var items = await baseQuery
            .Skip((query.NormalizedPage - 1) * query.NormalizedPageSize)
            .Take(query.NormalizedPageSize)
            .Select(u => new UserSummaryDto(
                u.Id,
                u.Username,
                u.PhoneNumber,
                u.IsActive,
                u.IsPhoneVerified,
                u.FailedLoginAttempts,
                u.LockoutEndUtc,
                u.LastLoginAtUtc,
                u.UserRoles.Select(ur => ur.Role.Code).ToArray(),
                u.CreatedAtUtc))
            .ToListAsync(ct);

        return new PagedResult<UserSummaryDto>(items, query.NormalizedPage, query.NormalizedPageSize, totalCount);
    }

    public async Task<Result<UserDetailDto>> GetUserByIdAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await _db.Users
            .AsNoTracking()
            .Include(u => u.Employee)
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.RolePermissions)
                        .ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null)
        {
            return Result.Failure<UserDetailDto>(new Error("user.not_found", "کاربر یافت نشد.", ErrorType.NotFound));
        }

        var roles = user.UserRoles.Select(ur => ur.Role.Code).Distinct().ToArray();
        var permissions = user.UserRoles
            .SelectMany(ur => ur.Role.RolePermissions)
            .Select(rp => rp.Permission.Code)
            .Distinct()
            .ToArray();

        return Result.Success(new UserDetailDto(
            user.Id,
            user.Username,
            user.PhoneNumber,
            user.Email,
            user.IsActive,
            user.IsPhoneVerified,
            user.MustChangePassword,
            user.FailedLoginAttempts,
            user.LockoutEndUtc,
            user.LastLoginAtUtc,
            user.LastLoginIp,
            roles,
            permissions,
            user.Employee?.Id,
            user.Employee?.PersonnelCode,
            user.CreatedAtUtc));
    }

    public async Task<Result> UpdateUserRolesAsync(Guid targetUserId, UpdateUserRolesRequest request, CancellationToken ct = default)
    {
        string[]? previousCodes = null;
        List<string>? requestedCodesSnapshot = null;

        var txResult = await _db.ExecuteInTransactionAsync(async innerCt =>
        {
            var user = await _db.Users
                .Include(u => u.UserRoles)
                    .ThenInclude(ur => ur.Role)
                .FirstOrDefaultAsync(u => u.Id == targetUserId, innerCt);

            if (user is null)
            {
                return Result.Failure(new Error("user.not_found", "کاربر یافت نشد.", ErrorType.NotFound));
            }

            var requestedCodes = request.RoleCodes.Distinct(StringComparer.Ordinal).ToList();
            var rolesToAssign = await _db.Roles.Where(r => requestedCodes.Contains(r.Code)).ToListAsync(innerCt);
            if (rolesToAssign.Count != requestedCodes.Count)
            {
                return Result.Failure(new Error("role.invalid", "یک یا چند نقش نامعتبر است.", ErrorType.Validation));
            }

            var currentCodes = user.UserRoles.Select(ur => ur.Role.Code).ToArray();
            var currentlyIsGm = currentCodes.Contains(SystemRoles.GeneralManager);
            var willBeGm = requestedCodes.Contains(SystemRoles.GeneralManager);

            if (!currentlyIsGm && willBeGm && user.IsActive)
            {
                var activeGmCount = await _db.UserRoles.CountAsync(
                    ur => ur.Role.Code == SystemRoles.GeneralManager && ur.User.IsActive, innerCt);

                if (activeGmCount >= SystemRoles.MaxGeneralManagers)
                {
                    return Result.Failure(new Error(
                        "role.gm_limit_reached",
                        $"حداکثر {SystemRoles.MaxGeneralManagers} حساب مستقل مدیر کل در ساختار سازمانی مجاز است.",
                        ErrorType.Conflict));
                }
            }

            if (currentlyIsGm && !willBeGm)
            {
                var activeGmCount = await _db.UserRoles.CountAsync(
                    ur => ur.Role.Code == SystemRoles.GeneralManager && ur.User.IsActive, innerCt);

                if (activeGmCount <= 1)
                {
                    return Result.Failure(new Error(
                        "role.last_gm_protected",
                        "نمی‌توان نقش آخرین مدیر کل فعال سامانه را حذف کرد.",
                        ErrorType.Conflict));
                }
            }

            var now = _clock.UtcNow;
            var requestedRoleIds = rolesToAssign.Select(r => r.Id).ToHashSet();

            // Diff-based update prevents EF Core ChangeTracker composite-key (UserId, RoleId) duplicate tracking exceptions.
            var rolesToRemove = user.UserRoles
                .Where(ur => !requestedRoleIds.Contains(ur.RoleId))
                .ToList();
            foreach (var removed in rolesToRemove)
            {
                user.UserRoles.Remove(removed);
            }

            var existingRoleIds = user.UserRoles.Select(ur => ur.RoleId).ToHashSet();
            foreach (var role in rolesToAssign.Where(r => !existingRoleIds.Contains(r.Id)))
            {
                user.UserRoles.Add(new UserRole
                {
                    UserId = user.Id,
                    RoleId = role.Id,
                    AssignedAtUtc = now,
                    AssignedByUserId = _currentUser.UserId
                });
            }

            // Rotate security stamp so updated permissions take effect immediately.
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            user.UpdatedAtUtc = now;

            await _db.SaveChangesAsync(innerCt);

            previousCodes = currentCodes;
            requestedCodesSnapshot = requestedCodes;
            return Result.Success();
        }, ct);

        if (txResult.IsSuccess)
        {
            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "USER_ROLES_UPDATED",
                EntityName: nameof(User),
                RecordId: targetUserId.ToString(),
                OldValues: new { Roles = previousCodes },
                NewValues: new { Roles = requestedCodesSnapshot },
                Reason: request.Reason.Trim(),
                IsSecurityEvent: true,
                StatusCode: 204), ct);
        }

        return txResult;
    }

    public async Task<Result> ToggleUserStatusAsync(Guid targetUserId, ToggleUserStatusRequest request, CancellationToken ct = default)
    {
        if (_currentUser.UserId == targetUserId && !request.IsActive)
        {
            return Result.Failure(new Error("user.self_deactivate_blocked", "کاربر نمی‌تواند حساب فعال خود را غیرفعال کند.", ErrorType.Conflict));
        }

        var user = await _db.Users
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == targetUserId, ct);

        if (user is null)
        {
            return Result.Failure(new Error("user.not_found", "کاربر یافت نشد.", ErrorType.NotFound));
        }

        var isGm = user.UserRoles.Any(ur => ur.Role.Code == SystemRoles.GeneralManager);
        if (isGm)
        {
            var activeGmCount = await _db.UserRoles.CountAsync(
                ur => ur.Role.Code == SystemRoles.GeneralManager && ur.User.IsActive, ct);

            if (!request.IsActive && user.IsActive && activeGmCount <= 1)
            {
                return Result.Failure(new Error("user.last_gm_protected", "نمی‌توان آخرین مدیر کل فعال سامانه را غیرفعال کرد.", ErrorType.Conflict));
            }

            if (request.IsActive && !user.IsActive && activeGmCount >= SystemRoles.MaxGeneralManagers)
            {
                return Result.Failure(new Error("role.gm_limit_reached", $"حداکثر {SystemRoles.MaxGeneralManagers} مدیر کل فعال مجاز است.", ErrorType.Conflict));
            }
        }

        var previous = user.IsActive;
        var now = _clock.UtcNow;
        user.IsActive = request.IsActive;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.UpdatedAtUtc = now;

        if (!request.IsActive)
        {
            var activeTokens = await _db.RefreshTokens
                .Where(rt => rt.UserId == user.Id && rt.RevokedAtUtc == null)
                .ToListAsync(ct);

            foreach (var token in activeTokens)
            {
                token.RevokedAtUtc = now;
                token.RevokedByUserId = _currentUser.UserId;
                token.RevocationReason = $"Account deactivated: {request.Reason.Trim()}";
                token.UpdatedAtUtc = now;
            }
        }

        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: request.IsActive ? "USER_ACTIVATED" : "USER_DEACTIVATED",
            EntityName: nameof(User),
            RecordId: user.Id.ToString(),
            OldValues: new { IsActive = previous },
            NewValues: new { IsActive = request.IsActive },
            Reason: request.Reason.Trim(),
            IsSecurityEvent: true,
            StatusCode: 204), ct);

        return Result.Success();
    }

    public async Task<Result> UnlockUserAsync(Guid targetUserId, string reason, CancellationToken ct = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == targetUserId, ct);
        if (user is null)
        {
            return Result.Failure(new Error("user.not_found", "کاربر یافت نشد.", ErrorType.NotFound));
        }

        var oldState = new { user.FailedLoginAttempts, user.LockoutEndUtc };
        user.FailedLoginAttempts = 0;
        user.LockoutEndUtc = null;
        user.UpdatedAtUtc = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "USER_UNLOCKED",
            EntityName: nameof(User),
            RecordId: user.Id.ToString(),
            OldValues: oldState,
            NewValues: new { user.FailedLoginAttempts, user.LockoutEndUtc },
            Reason: reason,
            IsSecurityEvent: true,
            StatusCode: 204), ct);

        return Result.Success();
    }
}
