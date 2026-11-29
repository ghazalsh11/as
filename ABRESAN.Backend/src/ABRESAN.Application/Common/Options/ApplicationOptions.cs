using System.ComponentModel.DataAnnotations;

namespace ABRESAN.Application.Common.Options;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required]
    [MinLength(32, ErrorMessage = "Jwt:SigningKey must be at least 32 characters long.")]
    public string SigningKey { get; set; } = string.Empty;

    [Required]
    public string Issuer { get; set; } = "abresan-factory-backend";

    [Required]
    public string Audience { get; set; } = "abresan-factory-clients";

    [Range(5, 120)]
    public int AccessTokenMinutes { get; set; } = 15;

    [Range(1, 90)]
    public int RefreshTokenDays { get; set; } = 14;
}

public sealed class AuthSecurityOptions
{
    public const string SectionName = "AuthSecurity";

    [Range(3, 15)]
    public int MaxFailedLoginAttempts { get; set; } = 5;

    [Range(1, 1440)]
    public int LockoutMinutes { get; set; } = 15;

    [Range(8, 128)]
    public int MinimumPasswordLength { get; set; } = 10;

    [Range(5, 500)]
    public int AuthRateLimitPerMinute { get; set; } = 20;
}

public sealed class BootstrapOptions
{
    public const string SectionName = "Bootstrap";

    public bool Enabled { get; set; }

    /// <summary>
    /// High-entropy one-time secret supplied strictly via environment variables or OS secret store.
    /// NEVER commit a production value to Git or appsettings.json.
    /// </summary>
    public string? SetupSecret { get; set; }
}

public sealed class NetworkPolicyOptions
{
    public const string SectionName = "NetworkPolicy";

    public bool EnforceFactoryLanForStandardAttendance { get; set; } = true;
    public bool EnforceManagerNetworkPolicy { get; set; } = true;
    public List<string> TrustedProxies { get; set; } = [];
    public List<string> FactoryLanCidrs { get; set; } = [];
    public List<string> ManagerVpnCidrs { get; set; } = [];
}

public sealed class AttendanceOptions
{
    public const string SectionName = "Attendance";

    /// <summary>
    /// Hours after which an open check-in without checkout is automatically flagged as Incomplete for managerial review.
    /// Incomplete records are NEVER auto-completed or deleted.
    /// </summary>
    [Range(4, 48)]
    public int IncompleteThresholdHours { get; set; } = 16;

    /// <summary>
    /// Maximum number of offline-buffered events accepted in a single sync batch.
    /// </summary>
    [Range(1, 200)]
    public int MaxOfflineSyncBatchSize { get; set; } = 50;

    /// <summary>
    /// Maximum age (in days) of an offline device-claimed event allowed for sync.
    /// </summary>
    [Range(1, 60)]
    public int MaxOfflineEventAgeDays { get; set; } = 14;

    /// <summary>
    /// Minimum cooldown seconds between consecutive check-ins or check-outs to prevent rapid double-punches.
    /// </summary>
    [Range(0, 600)]
    public int DuplicatePunchCooldownSeconds { get; set; } = 60;
}

public sealed class OtpOptions
{
    public const string SectionName = "Otp";

    public string Provider { get; set; } = "None";
    public bool RequirePhoneVerificationOnRegister { get; set; }
}

public sealed class CorsOptions
{
    public const string SectionName = "Cors";

    public List<string> AllowedOrigins { get; set; } = [];
}
