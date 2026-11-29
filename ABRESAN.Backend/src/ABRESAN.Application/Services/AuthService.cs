using System.Security.Cryptography;
using System.Text;
using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Application.Common.Options;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Common;
using ABRESAN.Domain.Contracts;
using ABRESAN.Domain.Entities;
using ABRESAN.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ABRESAN.Application.Services;

public sealed class AuthService
{
    private readonly IAbresanDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITokenService _tokenService;
    private readonly IDateTimeProvider _clock;
    private readonly IAuditLogService _audit;
    private readonly ICurrentUserService _currentUser;
    private readonly IPersonnelCodeGenerator _personnelCodeGenerator;
    private readonly IOtpProvider _otpProvider;
    private readonly AuthSecurityOptions _securityOptions;
    private readonly BootstrapOptions _bootstrapOptions;
    private readonly OtpOptions _otpOptions;

    public AuthService(
        IAbresanDbContext db,
        IPasswordHasher passwordHasher,
        ITokenService tokenService,
        IDateTimeProvider clock,
        IAuditLogService audit,
        ICurrentUserService currentUser,
        IPersonnelCodeGenerator personnelCodeGenerator,
        IOtpProvider otpProvider,
        IOptions<AuthSecurityOptions> securityOptions,
        IOptions<BootstrapOptions> bootstrapOptions,
        IOptions<OtpOptions> otpOptions)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
        _clock = clock;
        _audit = audit;
        _currentUser = currentUser;
        _personnelCodeGenerator = personnelCodeGenerator;
        _otpProvider = otpProvider;
        _securityOptions = securityOptions.Value;
        _bootstrapOptions = bootstrapOptions.Value;
        _otpOptions = otpOptions.Value;
    }

    public async Task<BootstrapStatusResponse> GetBootstrapStatusAsync(CancellationToken ct = default)
    {
        var gmCount = await CountActiveGeneralManagersAsync(ct);
        return new BootstrapStatusResponse(
            IsBootstrapped: gmCount > 0,
            ExistingGeneralManagerCount: gmCount,
            MaxGeneralManagers: SystemRoles.MaxGeneralManagers,
            IsBootstrapEndpointEnabled: _bootstrapOptions.Enabled && !string.IsNullOrWhiteSpace(_bootstrapOptions.SetupSecret));
    }

    public async Task<Result<IReadOnlyList<AuthenticatedUserDto>>> BootstrapGeneralManagersAsync(
        BootstrapGeneralManagersRequest request,
        string? suppliedBootstrapSecret,
        CancellationToken ct = default)
    {
        if (!_bootstrapOptions.Enabled || string.IsNullOrWhiteSpace(_bootstrapOptions.SetupSecret) || _bootstrapOptions.SetupSecret.Length < 32)
        {
            return Result.Failure<IReadOnlyList<AuthenticatedUserDto>>(
                new Error("bootstrap.disabled", "فرایند راه‌اندازی اولیه غیرفعال است یا کلید محرمانه Bootstrap پیکربندی نشده است.", ErrorType.Forbidden));
        }

        if (string.IsNullOrWhiteSpace(suppliedBootstrapSecret) ||
            !FixedTimeEqualsUtf8(suppliedBootstrapSecret, _bootstrapOptions.SetupSecret))
        {
            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "BOOTSTRAP_SECRET_REJECTED",
                EntityName: "Bootstrap",
                RecordId: null,
                Reason: "Invalid bootstrap setup secret supplied.",
                IsSecurityEvent: true,
                StatusCode: 403), ct);

            return Result.Failure<IReadOnlyList<AuthenticatedUserDto>>(
                new Error("bootstrap.invalid_secret", "کلید محرمانه راه‌اندازی اولیه نامعتبر است.", ErrorType.Forbidden));
        }

        if (request.Managers.Count is < 1 or > SystemRoles.MaxGeneralManagers)
        {
            return Result.Failure<IReadOnlyList<AuthenticatedUserDto>>(
                new Error("bootstrap.invalid_count", $"تعداد مدیران کل باید بین ۱ تا {SystemRoles.MaxGeneralManagers} حساب مستقل باشد.", ErrorType.Validation));
        }

        var duplicateUsernames = request.Managers
            .GroupBy(m => m.Username.Trim().ToUpperInvariant())
            .Any(g => g.Count() > 1);
        if (duplicateUsernames)
        {
            return Result.Failure<IReadOnlyList<AuthenticatedUserDto>>(
                new Error("bootstrap.duplicate_username", "نام کاربری مدیران کل باید مستقل و غیرتکراری باشد.", ErrorType.Validation));
        }

        var duplicatePersonnelCodes = request.Managers
            .Where(m => !string.IsNullOrWhiteSpace(m.PersonnelCode))
            .GroupBy(m => m.PersonnelCode!.Trim().ToUpperInvariant())
            .Any(g => g.Count() > 1);
        if (duplicatePersonnelCodes)
        {
            return Result.Failure<IReadOnlyList<AuthenticatedUserDto>>(
                new Error("bootstrap.duplicate_personnel_code", "شماره پرسنلی مدیران کل در یک درخواست نباید تکراری باشد.", ErrorType.Validation));
        }

        var createdAudits = new List<(Guid UserId, string Username, string PersonnelCode)>(request.Managers.Count);

        var txResult = await _db.ExecuteInTransactionAsync(async innerCt =>
        {
            createdAudits.Clear();

            var existingGmCount = await CountActiveGeneralManagersAsync(innerCt);
            if (existingGmCount > 0)
            {
                return Result.Failure<IReadOnlyList<AuthenticatedUserDto>>(
                    new Error("bootstrap.already_completed", "راه‌اندازی اولیه مدیران کل قبلاً انجام شده است و قابل تکرار نیست.", ErrorType.Conflict));
            }

            var gmRole = await _db.Roles
                .Include(r => r.RolePermissions)
                .ThenInclude(rp => rp.Permission)
                .FirstOrDefaultAsync(r => r.Code == SystemRoles.GeneralManager, innerCt);

            if (gmRole is null)
            {
                return Result.Failure<IReadOnlyList<AuthenticatedUserDto>>(
                    new Error("bootstrap.role_missing", "نقش سیستمی مدیر کل در دیتابیس یافت نشد. ابتدا Seed نقش‌ها را اجرا کنید.", ErrorType.Failure));
            }

            var now = _clock.UtcNow;
            var createdDtos = new List<AuthenticatedUserDto>(request.Managers.Count);
            var gmPermissions = gmRole.RolePermissions.Select(rp => rp.Permission.Code).Distinct().ToArray();

            foreach (var input in request.Managers)
            {
                var normalizedUsername = input.Username.Trim().ToUpperInvariant();
                if (await _db.Users.AnyAsync(u => u.NormalizedUsername == normalizedUsername, innerCt))
                {
                    return Result.Failure<IReadOnlyList<AuthenticatedUserDto>>(
                        new Error("auth.username_exists", $"نام کاربری '{input.Username}' قبلاً ثبت شده است.", ErrorType.Conflict));
                }

                var personnelCode = string.IsNullOrWhiteSpace(input.PersonnelCode)
                    ? await _personnelCodeGenerator.GenerateNextAsync(innerCt)
                    : input.PersonnelCode.Trim().ToUpperInvariant();

                if (await _db.Employees.AnyAsync(e => e.PersonnelCode == personnelCode, innerCt))
                {
                    return Result.Failure<IReadOnlyList<AuthenticatedUserDto>>(
                        new Error("employee.personnel_code_exists", $"شماره پرسنلی '{personnelCode}' تکراری است.", ErrorType.Conflict));
                }

                var user = new User
                {
                    Username = input.Username.Trim(),
                    NormalizedUsername = normalizedUsername,
                    PhoneNumber = NormalizePhone(input.PhoneNumber),
                    Email = input.Email?.Trim(),
                    NormalizedEmail = input.Email?.Trim().ToUpperInvariant(),
                    PasswordHash = _passwordHasher.HashPassword(input.Password),
                    SecurityStamp = Guid.NewGuid().ToString("N"),
                    IsActive = true,
                    IsPhoneVerified = false,
                    MustChangePassword = false,
                    CreatedAtUtc = now
                };

                var employee = new Employee
                {
                    PersonnelCode = personnelCode,
                    User = user,
                    FirstName = input.FirstName.Trim(),
                    LastName = input.LastName.Trim(),
                    MobileNumber = user.PhoneNumber,
                    HireDateUtc = now,
                    Status = EmploymentStatus.Active,
                    CreatedAtUtc = now
                };

                user.UserRoles.Add(new UserRole
                {
                    User = user,
                    RoleId = gmRole.Id,
                    AssignedAtUtc = now
                });

                _db.Users.Add(user);
                _db.Employees.Add(employee);
                await _db.SaveChangesAsync(innerCt);

                createdAudits.Add((user.Id, user.Username, employee.PersonnelCode));

                createdDtos.Add(new AuthenticatedUserDto(
                    user.Id,
                    user.Username,
                    user.PhoneNumber,
                    user.IsPhoneVerified,
                    user.MustChangePassword,
                    [SystemRoles.GeneralManager],
                    gmPermissions,
                    employee.Id,
                    employee.PersonnelCode));
            }

            return Result.Success<IReadOnlyList<AuthenticatedUserDto>>(createdDtos);
        }, ct);

        if (txResult.IsSuccess)
        {
            foreach (var entry in createdAudits)
            {
                await _audit.WriteAsync(new AuditEntryInput(
                    ActionType: "BOOTSTRAP_GENERAL_MANAGER_CREATED",
                    EntityName: nameof(User),
                    RecordId: entry.UserId.ToString(),
                    NewValues: new { entry.Username, entry.PersonnelCode, Role = SystemRoles.GeneralManager },
                    Reason: "Controlled initial General Manager bootstrap.",
                    IsSecurityEvent: true,
                    OverrideActorUserId: entry.UserId,
                    OverrideActorUsername: entry.Username,
                    StatusCode: 201), ct);
            }
        }

        return txResult;
    }

    public async Task<Result<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var normalizedUsername = request.Username.Trim().ToUpperInvariant();

        var user = await _db.Users
            .Include(u => u.Employee)
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.RolePermissions)
                        .ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(u => u.NormalizedUsername == normalizedUsername, ct);

        if (user is null)
        {
            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "LOGIN_FAILED_UNKNOWN_USER",
                EntityName: nameof(User),
                RecordId: null,
                NewValues: new { AttemptedUsername = request.Username.Trim() },
                Reason: "Invalid credentials.",
                IsSecurityEvent: true,
                StatusCode: 401), ct);

            return Result.Failure<LoginResponse>(
                new Error("auth.invalid_credentials", "نام کاربری یا رمز عبور نادرست است.", ErrorType.Unauthorized));
        }

        if (!user.IsActive)
        {
            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "LOGIN_BLOCKED_INACTIVE_ACCOUNT",
                EntityName: nameof(User),
                RecordId: user.Id.ToString(),
                Reason: "Account is deactivated.",
                IsSecurityEvent: true,
                OverrideActorUserId: user.Id,
                OverrideActorUsername: user.Username,
                StatusCode: 403), ct);

            return Result.Failure<LoginResponse>(
                new Error("auth.account_inactive", "حساب کاربری غیرفعال است.", ErrorType.Forbidden));
        }

        if (user.LockoutEndUtc.HasValue && user.LockoutEndUtc.Value > now)
        {
            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "LOGIN_BLOCKED_LOCKED_OUT",
                EntityName: nameof(User),
                RecordId: user.Id.ToString(),
                Reason: $"Locked until {user.LockoutEndUtc.Value:O}",
                IsSecurityEvent: true,
                OverrideActorUserId: user.Id,
                OverrideActorUsername: user.Username,
                StatusCode: 429), ct);

            return Result.Failure<LoginResponse>(
                new Error("auth.account_locked", "به دلیل تلاش‌های ناموفق متعدد، حساب کاربری موقتاً قفل شده است.", ErrorType.TooManyRequests));
        }

        if (!_passwordHasher.VerifyPassword(request.Password, user.PasswordHash))
        {
            user.FailedLoginAttempts += 1;
            if (user.FailedLoginAttempts >= _securityOptions.MaxFailedLoginAttempts)
            {
                user.LockoutEndUtc = now.AddMinutes(_securityOptions.LockoutMinutes);
            }

            user.UpdatedAtUtc = now;
            await _db.SaveChangesAsync(ct);

            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "LOGIN_FAILED_INVALID_PASSWORD",
                EntityName: nameof(User),
                RecordId: user.Id.ToString(),
                NewValues: new { user.FailedLoginAttempts, user.LockoutEndUtc },
                Reason: "Invalid password.",
                IsSecurityEvent: true,
                OverrideActorUserId: user.Id,
                OverrideActorUsername: user.Username,
                StatusCode: 401), ct);

            return Result.Failure<LoginResponse>(
                new Error("auth.invalid_credentials", "نام کاربری یا رمز عبور نادرست است.", ErrorType.Unauthorized));
        }

        // Handle independent client device registration/check
        Device? device = null;
        if (!string.IsNullOrWhiteSpace(request.DeviceIdentifier))
        {
            var deviceIdKey = request.DeviceIdentifier.Trim();
            device = await _db.Devices.FirstOrDefaultAsync(
                d => d.UserId == user.Id && d.DeviceIdentifier == deviceIdKey, ct);

            if (device is not null && device.IsRevoked)
            {
                await _audit.WriteAsync(new AuditEntryInput(
                    ActionType: "LOGIN_BLOCKED_REVOKED_DEVICE",
                    EntityName: nameof(Device),
                    RecordId: device.Id.ToString(),
                    Reason: "Revoked device attempted login.",
                    IsSecurityEvent: true,
                    OverrideActorUserId: user.Id,
                    OverrideActorUsername: user.Username,
                    StatusCode: 403), ct);

                return Result.Failure<LoginResponse>(
                    new Error("auth.device_revoked", "دسترسی این دستگاه توسط مدیریت لغو شده است.", ErrorType.Forbidden));
            }

            if (device is null)
            {
                device = new Device
                {
                    UserId = user.Id,
                    DeviceIdentifier = deviceIdKey,
                    DeviceName = string.IsNullOrWhiteSpace(request.DeviceName) ? "Unknown Device" : request.DeviceName.Trim(),
                    Platform = request.Platform,
                    AppVersion = request.AppVersion?.Trim(),
                    IsTrusted = false,
                    IsRevoked = false,
                    RegisteredAtUtc = now,
                    LastSeenAtUtc = now,
                    CreatedAtUtc = now
                };
                _db.Devices.Add(device);
            }
            else
            {
                device.LastSeenAtUtc = now;
                device.AppVersion = request.AppVersion?.Trim() ?? device.AppVersion;
                device.UpdatedAtUtc = now;
            }
        }

        user.FailedLoginAttempts = 0;
        user.LockoutEndUtc = null;
        user.LastLoginAtUtc = now;
        user.LastLoginIp = _currentUser.ClientIpAddress;
        user.UpdatedAtUtc = now;

        var roles = user.UserRoles.Select(ur => ur.Role.Code).Distinct().ToArray();
        var permissions = user.UserRoles
            .SelectMany(ur => ur.Role.RolePermissions)
            .Select(rp => rp.Permission.Code)
            .Distinct()
            .ToArray();

        var tokenPair = _tokenService.IssueTokenPair(user, roles, permissions);

        var refreshTokenEntity = new RefreshToken
        {
            UserId = user.Id,
            Device = device,
            TokenHash = tokenPair.RefreshTokenHash,
            TokenFamilyId = tokenPair.TokenFamilyId,
            ExpiresAtUtc = tokenPair.RefreshTokenExpiresAtUtc,
            CreatedAtUtc = now,
            CreatedByIp = _currentUser.ClientIpAddress,
            UserAgent = _currentUser.UserAgent
        };

        _db.RefreshTokens.Add(refreshTokenEntity);
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "LOGIN_SUCCEEDED",
            EntityName: nameof(User),
            RecordId: user.Id.ToString(),
            NewValues: new { DeviceId = device?.Id, Roles = roles },
            IsSecurityEvent: true,
            OverrideActorUserId: user.Id,
            OverrideActorUsername: user.Username,
            StatusCode: 200), ct);

        return Result.Success(new LoginResponse(
            tokenPair.AccessToken,
            tokenPair.AccessTokenExpiresAtUtc,
            tokenPair.RefreshTokenPlaintext,
            tokenPair.RefreshTokenExpiresAtUtc,
            new AuthenticatedUserDto(
                user.Id,
                user.Username,
                user.PhoneNumber,
                user.IsPhoneVerified,
                user.MustChangePassword,
                roles,
                permissions,
                user.Employee?.Id,
                user.Employee?.PersonnelCode)));
    }

    public async Task<Result<LoginResponse>> RefreshAsync(RefreshTokenRequest request, CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var tokenHash = _tokenService.ComputeSha256Hash(request.RefreshToken);

        var existingToken = await _db.RefreshTokens
            .Include(rt => rt.Device)
            .Include(rt => rt.User)
                .ThenInclude(u => u.Employee)
            .Include(rt => rt.User)
                .ThenInclude(u => u.UserRoles)
                    .ThenInclude(ur => ur.Role)
                        .ThenInclude(r => r.RolePermissions)
                            .ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);

        if (existingToken is null)
        {
            return Result.Failure<LoginResponse>(
                new Error("auth.invalid_refresh_token", "نشست نامعتبر است.", ErrorType.Unauthorized));
        }

        // Reuse detection: if an already-revoked refresh token is presented, revoke the entire token family.
        if (existingToken.RevokedAtUtc.HasValue)
        {
            var familyTokens = await _db.RefreshTokens
                .Where(rt => rt.UserId == existingToken.UserId &&
                             rt.TokenFamilyId == existingToken.TokenFamilyId &&
                             rt.RevokedAtUtc == null)
                .ToListAsync(ct);

            foreach (var token in familyTokens)
            {
                token.RevokedAtUtc = now;
                token.RevocationReason = "Refresh token reuse detected; family revoked.";
                token.UpdatedAtUtc = now;
            }

            await _db.SaveChangesAsync(ct);

            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "REFRESH_TOKEN_REUSE_DETECTED",
                EntityName: nameof(RefreshToken),
                RecordId: existingToken.Id.ToString(),
                Reason: "Possible stolen refresh token replay; token family revoked.",
                IsSecurityEvent: true,
                OverrideActorUserId: existingToken.UserId,
                OverrideActorUsername: existingToken.User.Username,
                StatusCode: 401), ct);

            return Result.Failure<LoginResponse>(
                new Error("auth.token_reuse_detected", "نشست به دلیل تشخیص استفاده مجدد غیرمجاز لغو شد. لطفاً مجدداً وارد شوید.", ErrorType.Unauthorized));
        }

        if (existingToken.ExpiresAtUtc <= now)
        {
            return Result.Failure<LoginResponse>(
                new Error("auth.refresh_token_expired", "اعتبار نشست به پایان رسیده است.", ErrorType.Unauthorized));
        }

        var user = existingToken.User;
        if (!user.IsActive)
        {
            return Result.Failure<LoginResponse>(
                new Error("auth.account_inactive", "حساب کاربری غیرفعال است.", ErrorType.Forbidden));
        }

        if (existingToken.Device is { IsRevoked: true })
        {
            return Result.Failure<LoginResponse>(
                new Error("auth.device_revoked", "دسترسی این دستگاه لغو شده است.", ErrorType.Forbidden));
        }

        var roles = user.UserRoles.Select(ur => ur.Role.Code).Distinct().ToArray();
        var permissions = user.UserRoles
            .SelectMany(ur => ur.Role.RolePermissions)
            .Select(rp => rp.Permission.Code)
            .Distinct()
            .ToArray();

        var newPair = _tokenService.IssueTokenPair(user, roles, permissions, existingToken.TokenFamilyId);

        existingToken.RevokedAtUtc = now;
        existingToken.RevocationReason = "Rotated";
        existingToken.ReplacedByTokenHash = newPair.RefreshTokenHash;
        existingToken.UpdatedAtUtc = now;

        var replacement = new RefreshToken
        {
            UserId = user.Id,
            DeviceId = existingToken.DeviceId,
            TokenHash = newPair.RefreshTokenHash,
            TokenFamilyId = newPair.TokenFamilyId,
            ExpiresAtUtc = newPair.RefreshTokenExpiresAtUtc,
            CreatedAtUtc = now,
            CreatedByIp = _currentUser.ClientIpAddress,
            UserAgent = _currentUser.UserAgent
        };

        _db.RefreshTokens.Add(replacement);
        await _db.SaveChangesAsync(ct);

        return Result.Success(new LoginResponse(
            newPair.AccessToken,
            newPair.AccessTokenExpiresAtUtc,
            newPair.RefreshTokenPlaintext,
            newPair.RefreshTokenExpiresAtUtc,
            new AuthenticatedUserDto(
                user.Id,
                user.Username,
                user.PhoneNumber,
                user.IsPhoneVerified,
                user.MustChangePassword,
                roles,
                permissions,
                user.Employee?.Id,
                user.Employee?.PersonnelCode)));
    }

    public async Task<Result> LogoutAsync(LogoutRequest request, CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure(new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var now = _clock.UtcNow;
        if (!string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            var hash = _tokenService.ComputeSha256Hash(request.RefreshToken);
            var token = await _db.RefreshTokens.FirstOrDefaultAsync(
                rt => rt.TokenHash == hash && rt.UserId == _currentUser.UserId.Value && rt.RevokedAtUtc == null, ct);

            if (token is not null)
            {
                token.RevokedAtUtc = now;
                token.RevokedByUserId = _currentUser.UserId;
                token.RevocationReason = "User logout";
                token.UpdatedAtUtc = now;
                await _db.SaveChangesAsync(ct);
            }
        }

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "LOGOUT",
            EntityName: nameof(User),
            RecordId: _currentUser.UserId.Value.ToString(),
            IsSecurityEvent: true,
            StatusCode: 204), ct);

        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<ActiveSessionDto>>> GetMyActiveSessionsAsync(CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure<IReadOnlyList<ActiveSessionDto>>(
                new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var now = _clock.UtcNow;
        var sessions = await _db.RefreshTokens
            .AsNoTracking()
            .Include(rt => rt.Device)
            .Where(rt => rt.UserId == _currentUser.UserId.Value && rt.RevokedAtUtc == null && rt.ExpiresAtUtc > now)
            .OrderByDescending(rt => rt.CreatedAtUtc)
            .Select(rt => new ActiveSessionDto(
                rt.Id,
                rt.DeviceId,
                rt.Device != null ? rt.Device.DeviceName : null,
                rt.Device != null ? rt.Device.Platform : null,
                rt.CreatedByIp,
                rt.CreatedAtUtc,
                rt.ExpiresAtUtc))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<ActiveSessionDto>>(sessions);
    }

    public async Task<Result> RevokeSessionAsync(Guid sessionId, string? reason, CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure(new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var token = await _db.RefreshTokens.FirstOrDefaultAsync(rt => rt.Id == sessionId, ct);
        if (token is null)
        {
            return Result.Failure(new Error("session.not_found", "نشست مورد نظر یافت نشد.", ErrorType.NotFound));
        }

        var isOwner = token.UserId == _currentUser.UserId.Value;
        var canManageAny = _currentUser.HasPermission(SystemPermissions.SessionsManageAny);
        if (!isOwner && !canManageAny)
        {
            return Result.Failure(new Error("session.forbidden", "شما مجوز لغو نشست کاربر دیگر را ندارید.", ErrorType.Forbidden));
        }

        var now = _clock.UtcNow;
        token.RevokedAtUtc = now;
        token.RevokedByUserId = _currentUser.UserId;
        token.RevocationReason = string.IsNullOrWhiteSpace(reason) ? "Manual session revocation" : reason.Trim();
        token.UpdatedAtUtc = now;
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "SESSION_REVOKED",
            EntityName: nameof(RefreshToken),
            RecordId: token.Id.ToString(),
            NewValues: new { TargetUserId = token.UserId, token.RevocationReason },
            Reason: token.RevocationReason,
            IsSecurityEvent: true,
            StatusCode: 204), ct);

        return Result.Success();
    }

    public async Task<Result> RevokeAllSessionsForUserAsync(Guid targetUserId, string reason, CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure(new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var isOwner = targetUserId == _currentUser.UserId.Value;
        if (!isOwner && !_currentUser.HasPermission(SystemPermissions.SessionsManageAny))
        {
            return Result.Failure(new Error("session.forbidden", "مجوز لغو نشست‌های سایر کاربران را ندارید.", ErrorType.Forbidden));
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == targetUserId, ct);
        if (user is null)
        {
            return Result.Failure(new Error("user.not_found", "کاربر یافت نشد.", ErrorType.NotFound));
        }

        var now = _clock.UtcNow;
        var activeTokens = await _db.RefreshTokens
            .Where(rt => rt.UserId == targetUserId && rt.RevokedAtUtc == null)
            .ToListAsync(ct);

        foreach (var token in activeTokens)
        {
            token.RevokedAtUtc = now;
            token.RevokedByUserId = _currentUser.UserId;
            token.RevocationReason = reason;
            token.UpdatedAtUtc = now;
        }

        // Rotate security stamp to invalidate currently active access tokens immediately on stamp check.
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.UpdatedAtUtc = now;
        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "ALL_SESSIONS_REVOKED",
            EntityName: nameof(User),
            RecordId: targetUserId.ToString(),
            NewValues: new { RevokedCount = activeTokens.Count },
            Reason: reason,
            IsSecurityEvent: true,
            StatusCode: 204), ct);

        return Result.Success();
    }

    public async Task<Result<AuthenticatedUserDto>> RegisterByInvitationAsync(RegisterByInvitationRequest request, CancellationToken ct = default)
    {
        if (_otpOptions.RequirePhoneVerificationOnRegister && _otpProvider.GetStatus().State == OtpProviderState.NotConfigured)
        {
            return Result.Failure<AuthenticatedUserDto>(
                new Error("otp.not_configured", "احراز هویت شماره موبایل فعال است اما هیچ سرویس پیامک/OTP به سامانه متصل نشده است.", ErrorType.Unavailable));
        }

        var now = _clock.UtcNow;
        var codeHash = _tokenService.ComputeSha256Hash(request.InvitationCode.Trim());
        var normalizedPhone = NormalizePhone(request.PhoneNumber);
        var normalizedUsername = request.Username.Trim().ToUpperInvariant();

        Guid? auditUserId = null;
        string? auditUsername = null;
        string? auditPersonnelCode = null;
        string? auditRoleCode = null;
        Guid? auditInvitationId = null;

        var txResult = await _db.ExecuteInTransactionAsync(async innerCt =>
        {
            var invitation = await _db.Invitations.FirstOrDefaultAsync(i => i.CodeHash == codeHash, innerCt);
            if (invitation is null || invitation.IsRevoked || invitation.UsedAtUtc.HasValue || invitation.ExpiresAtUtc <= now)
            {
                return Result.Failure<AuthenticatedUserDto>(
                    new Error("invitation.invalid", "کد دعوت‌نامه نامعتبر، منقضی یا قبلاً استفاده شده است.", ErrorType.Validation));
            }

            if (!string.Equals(NormalizePhone(invitation.MobileNumber), normalizedPhone, StringComparison.Ordinal))
            {
                return Result.Failure<AuthenticatedUserDto>(
                    new Error("invitation.phone_mismatch", "شماره موبایل واردشده با دعوت‌نامه مطابقت ندارد.", ErrorType.Validation));
            }

            if (await _db.Users.AnyAsync(u => u.NormalizedUsername == normalizedUsername, innerCt))
            {
                return Result.Failure<AuthenticatedUserDto>(
                    new Error("auth.username_exists", "این نام کاربری قبلاً ثبت شده است.", ErrorType.Conflict));
            }

            var role = await _db.Roles
                .Include(r => r.RolePermissions)
                    .ThenInclude(rp => rp.Permission)
                .FirstOrDefaultAsync(r => r.Code == invitation.TargetRoleCode, innerCt);

            if (role is null)
            {
                return Result.Failure<AuthenticatedUserDto>(
                    new Error("role.not_found", "نقش مشخص‌شده در دعوت‌نامه یافت نشد.", ErrorType.Failure));
            }

            if (role.Code == SystemRoles.GeneralManager)
            {
                var existingGmCount = await CountActiveGeneralManagersAsync(innerCt);
                if (existingGmCount >= SystemRoles.MaxGeneralManagers)
                {
                    return Result.Failure<AuthenticatedUserDto>(
                        new Error("role.gm_limit_reached", $"حداکثر {SystemRoles.MaxGeneralManagers} حساب مدیر کل مستقل مجاز است.", ErrorType.Conflict));
                }
            }

            var personnelCode = string.IsNullOrWhiteSpace(invitation.PersonnelCode)
                ? await _personnelCodeGenerator.GenerateNextAsync(innerCt)
                : invitation.PersonnelCode.Trim().ToUpperInvariant();

            if (await _db.Employees.AnyAsync(e => e.PersonnelCode == personnelCode, innerCt))
            {
                return Result.Failure<AuthenticatedUserDto>(
                    new Error("employee.personnel_code_exists", "شماره پرسنلی اختصاص‌یافته تکراری است.", ErrorType.Conflict));
            }

            var user = new User
            {
                Username = request.Username.Trim(),
                NormalizedUsername = normalizedUsername,
                PhoneNumber = normalizedPhone,
                IsPhoneVerified = false,
                PasswordHash = _passwordHasher.HashPassword(request.Password),
                SecurityStamp = Guid.NewGuid().ToString("N"),
                IsActive = true,
                CreatedAtUtc = now
            };

            user.UserRoles.Add(new UserRole
            {
                User = user,
                RoleId = role.Id,
                AssignedAtUtc = now,
                AssignedByUserId = invitation.CreatedByUserId
            });

            var employee = new Employee
            {
                PersonnelCode = personnelCode,
                User = user,
                FirstName = request.FirstName.Trim(),
                LastName = request.LastName.Trim(),
                NationalCode = request.NationalCode?.Trim(),
                MobileNumber = normalizedPhone,
                DepartmentId = invitation.DepartmentId,
                WorkGroupId = invitation.WorkGroupId,
                PositionId = invitation.PositionId,
                HireDateUtc = now,
                Status = EmploymentStatus.Active,
                CreatedAtUtc = now
            };

            invitation.UsedAtUtc = now;
            invitation.UsedByUserId = user.Id;
            invitation.UpdatedAtUtc = now;

            _db.Users.Add(user);
            _db.Employees.Add(employee);
            await _db.SaveChangesAsync(innerCt);

            auditUserId = user.Id;
            auditUsername = user.Username;
            auditPersonnelCode = employee.PersonnelCode;
            auditRoleCode = role.Code;
            auditInvitationId = invitation.Id;

            var permissions = role.RolePermissions.Select(rp => rp.Permission.Code).Distinct().ToArray();

            return Result.Success(new AuthenticatedUserDto(
                user.Id,
                user.Username,
                user.PhoneNumber,
                user.IsPhoneVerified,
                user.MustChangePassword,
                [role.Code],
                permissions,
                employee.Id,
                employee.PersonnelCode));
        }, ct);

        if (txResult.IsSuccess && auditUserId.HasValue)
        {
            await _audit.WriteAsync(new AuditEntryInput(
                ActionType: "USER_REGISTERED_BY_INVITATION",
                EntityName: nameof(User),
                RecordId: auditUserId.Value.ToString(),
                NewValues: new { Username = auditUsername, PersonnelCode = auditPersonnelCode, Role = auditRoleCode, InvitationId = auditInvitationId },
                IsSecurityEvent: true,
                OverrideActorUserId: auditUserId.Value,
                OverrideActorUsername: auditUsername,
                StatusCode: 201), ct);
        }

        return txResult;
    }

    public async Task<Result> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue)
        {
            return Result.Failure(new Error("auth.unauthorized", "احراز هویت انجام نشده است.", ErrorType.Unauthorized));
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == _currentUser.UserId.Value, ct);
        if (user is null)
        {
            return Result.Failure(new Error("user.not_found", "کاربر یافت نشد.", ErrorType.NotFound));
        }

        if (!_passwordHasher.VerifyPassword(request.CurrentPassword, user.PasswordHash))
        {
            return Result.Failure(new Error("auth.wrong_current_password", "رمز عبور فعلی نادرست است.", ErrorType.Validation));
        }

        var now = _clock.UtcNow;
        user.PasswordHash = _passwordHasher.HashPassword(request.NewPassword);
        user.MustChangePassword = false;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.UpdatedAtUtc = now;

        var activeTokens = await _db.RefreshTokens
            .Where(rt => rt.UserId == user.Id && rt.RevokedAtUtc == null)
            .ToListAsync(ct);
        foreach (var token in activeTokens)
        {
            token.RevokedAtUtc = now;
            token.RevokedByUserId = user.Id;
            token.RevocationReason = "Password changed";
            token.UpdatedAtUtc = now;
        }

        await _db.SaveChangesAsync(ct);

        await _audit.WriteAsync(new AuditEntryInput(
            ActionType: "PASSWORD_CHANGED",
            EntityName: nameof(User),
            RecordId: user.Id.ToString(),
            Reason: "User changed own password; active sessions revoked.",
            IsSecurityEvent: true,
            StatusCode: 204), ct);

        return Result.Success();
    }

    public OtpStatusResponse GetOtpStatus()
    {
        var status = _otpProvider.GetStatus();
        return new OtpStatusResponse(
            status.State.ToString(),
            status.ProviderName,
            _otpOptions.RequirePhoneVerificationOnRegister,
            status.MessageFa);
    }

    private Task<int> CountActiveGeneralManagersAsync(CancellationToken ct)
    {
        return _db.UserRoles
            .CountAsync(ur => ur.Role.Code == SystemRoles.GeneralManager && ur.User.IsActive, ct);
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

    private static bool FixedTimeEqualsUtf8(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length &&
               CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }
}
