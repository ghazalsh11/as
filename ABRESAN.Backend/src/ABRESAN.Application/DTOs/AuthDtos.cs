using ABRESAN.Domain.Enums;

namespace ABRESAN.Application.DTOs;

public sealed record LoginRequest(
    string Username,
    string Password,
    string? DeviceIdentifier,
    string? DeviceName,
    DevicePlatform Platform = DevicePlatform.Unknown,
    string? AppVersion = null);

public sealed record LoginResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAtUtc,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAtUtc,
    AuthenticatedUserDto User);

public sealed record AuthenticatedUserDto(
    Guid Id,
    string Username,
    string PhoneNumber,
    bool IsPhoneVerified,
    bool MustChangePassword,
    IReadOnlyCollection<string> Roles,
    IReadOnlyCollection<string> Permissions,
    Guid? EmployeeId,
    string? PersonnelCode);

public sealed record RefreshTokenRequest(
    string RefreshToken,
    string? DeviceIdentifier);

public sealed record RevokeSessionRequest(
    string? Reason);

public sealed record LogoutRequest(
    string? RefreshToken);

public sealed record ActiveSessionDto(
    Guid SessionId,
    Guid? DeviceId,
    string? DeviceName,
    DevicePlatform? Platform,
    string? CreatedByIp,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc);

public sealed record RegisterByInvitationRequest(
    string InvitationCode,
    string Username,
    string PhoneNumber,
    string Password,
    string FirstName,
    string LastName,
    string? NationalCode,
    string? DeviceIdentifier,
    string? DeviceName,
    DevicePlatform Platform = DevicePlatform.AndroidEmployee);

public sealed record ChangePasswordRequest(
    string CurrentPassword,
    string NewPassword);

public sealed record BootstrapGeneralManagerInput(
    string Username,
    string PhoneNumber,
    string? Email,
    string Password,
    string FirstName,
    string LastName,
    string? PersonnelCode);

public sealed record BootstrapGeneralManagersRequest(
    IReadOnlyList<BootstrapGeneralManagerInput> Managers);

public sealed record BootstrapStatusResponse(
    bool IsBootstrapped,
    int ExistingGeneralManagerCount,
    int MaxGeneralManagers,
    bool IsBootstrapEndpointEnabled);

public sealed record OtpStatusResponse(
    string State,
    string ProviderName,
    bool RequirePhoneVerificationOnRegister,
    string MessageFa);
