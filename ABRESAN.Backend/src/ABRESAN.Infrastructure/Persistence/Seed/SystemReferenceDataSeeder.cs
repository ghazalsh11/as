using ABRESAN.Domain.Common;
using ABRESAN.Domain.Contracts;
using ABRESAN.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ABRESAN.Infrastructure.Persistence.Seed;

/// <summary>
/// Seeds ONLY static system reference metadata: Roles, Permissions, and RolePermission mappings.
/// STRICT POLICY: Never seeds fake users, managers, employees, devices, workshops, shifts, attendance, penalties, or rewards.
/// </summary>
public sealed class SystemReferenceDataSeeder
{
    private readonly AbresanDbContext _db;
    private readonly IDateTimeProvider _clock;

    public SystemReferenceDataSeeder(AbresanDbContext db, IDateTimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task SeedAsync(CancellationToken ct = default)
    {
        var now = _clock.UtcNow;

        // 1. Seed Roles
        var existingRoles = await _db.Roles.ToDictionaryAsync(r => r.Code, ct);
        foreach (var def in SystemRoles.All)
        {
            if (!existingRoles.TryGetValue(def.Code, out var role))
            {
                role = new Role
                {
                    Code = def.Code,
                    NameFa = def.NameFa,
                    Description = def.Description,
                    IsSystemRole = true,
                    CreatedAtUtc = now
                };
                _db.Roles.Add(role);
                existingRoles[def.Code] = role;
            }
        }

        // 2. Seed Permissions
        var existingPermissions = await _db.Permissions.ToDictionaryAsync(p => p.Code, ct);
        foreach (var def in SystemPermissions.All)
        {
            if (!existingPermissions.TryGetValue(def.Code, out var permission))
            {
                permission = new Permission
                {
                    Code = def.Code,
                    Module = def.Module,
                    NameFa = def.NameFa,
                    CreatedAtUtc = now
                };
                _db.Permissions.Add(permission);
                existingPermissions[def.Code] = permission;
            }
        }

        await _db.SaveChangesAsync(ct);

        // 3. Seed Role -> Permission mappings
        var existingMappings = await _db.RolePermissions
            .Select(rp => new { rp.RoleId, rp.PermissionId })
            .ToListAsync(ct);
        var mappingSet = existingMappings.Select(m => (m.RoleId, m.PermissionId)).ToHashSet();

        foreach (var (roleCode, permissionCodes) in SystemPermissions.RolePermissionMatrix)
        {
            var role = existingRoles[roleCode];
            foreach (var permCode in permissionCodes)
            {
                var perm = existingPermissions[permCode];
                if (!mappingSet.Contains((role.Id, perm.Id)))
                {
                    _db.RolePermissions.Add(new RolePermission
                    {
                        RoleId = role.Id,
                        PermissionId = perm.Id
                    });
                    mappingSet.Add((role.Id, perm.Id));
                }
            }
        }

        await _db.SaveChangesAsync(ct);
    }
}
