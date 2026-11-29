using System.Net;
using ABRESAN.Domain.Enums;

namespace ABRESAN.Domain.Contracts;

/// <summary>
/// Authoritative server-side UTC clock. Never trust client phone timestamps.
/// </summary>
public interface IDateTimeProvider
{
    DateTimeOffset UtcNow { get; }
}

public enum OtpProviderState
{
    NotConfigured = 0,
    Configured = 1
}

public sealed record OtpProviderStatus(
    OtpProviderState State,
    string ProviderName,
    string MessageFa);

public sealed record OtpSendResult(
    bool Succeeded,
    bool IsProviderConfigured,
    string? ReferenceId,
    string? ErrorMessage);

/// <summary>
/// Contract for SMS / OTP verification provider.
/// When no real SMS gateway is connected, implementations MUST explicitly report NotConfigured.
/// </summary>
public interface IOtpProvider
{
    OtpProviderStatus GetStatus();
    Task<OtpSendResult> SendVerificationCodeAsync(string phoneNumber, string code, CancellationToken cancellationToken = default);
}

public sealed record NetworkAccessEvaluation(
    IPAddress? ResolvedClientIp,
    bool IsViaTrustedProxy,
    NetworkZone Zone,
    bool IsAllowedForStandardAttendance,
    bool IsAllowedForManagerRemoteAccess,
    string ReasonCode);

/// <summary>
/// Evaluates network origin against configured Factory LAN CIDRs, Manager VPN CIDRs, and Trusted Reverse Proxies.
/// IP address alone is NEVER treated as employee or device identity.
/// </summary>
public interface INetworkAccessPolicy
{
    NetworkAccessEvaluation Evaluate(IPAddress? remoteIpAddress, string? forwardedForHeader);
}

/// <summary>
/// Idempotency contract for sensitive state-changing API operations.
/// </summary>
public interface IIdempotencyStore
{
    Task<IdempotencySnapshot?> GetAsync(string key, string path, CancellationToken cancellationToken = default);
    Task SaveAsync(IdempotencySnapshot snapshot, TimeSpan ttl, CancellationToken cancellationToken = default);
}

public sealed record IdempotencySnapshot(
    string IdempotencyKey,
    string RequestPath,
    string RequestHash,
    int ResponseStatusCode,
    string ResponseBodyJson);
