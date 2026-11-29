using ABRESAN.Domain.Common;

namespace ABRESAN.Domain.Entities;

/// <summary>
/// Append-only, immutable security and operational audit trail.
/// Updates and deletions are strictly blocked at both API and DbContext layers.
/// </summary>
public sealed class AuditLog
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? ActorUserId { get; set; }
    public string? ActorUsername { get; set; }
    public string? ActorRolesSnapshot { get; set; }

    public string ActionType { get; set; } = string.Empty;
    public string EntityName { get; set; } = string.Empty;
    public string? RecordId { get; set; }

    public string? OldValuesJson { get; set; }
    public string? NewValuesJson { get; set; }
    public string? Reason { get; set; }

    public DateTimeOffset OccurredAtUtc { get; set; }
    public string RequestId { get; set; } = string.Empty;
    public string? CorrelationId { get; set; }
    public string? ClientIpAddress { get; set; }
    public string? UserAgent { get; set; }
    public string? HttpMethod { get; set; }
    public string? RequestPath { get; set; }
    public int? StatusCode { get; set; }
    public bool IsSecurityEvent { get; set; }
}

public sealed class SystemSetting : BaseEntity
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string ValueType { get; set; } = "string";
    public string Category { get; set; } = "General";
    public string Description { get; set; } = string.Empty;
    public bool IsSecret { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}

public sealed class IdempotencyRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string IdempotencyKey { get; set; } = string.Empty;
    public string RequestPath { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public int ResponseStatusCode { get; set; }
    public string ResponseBodyJson { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
}
