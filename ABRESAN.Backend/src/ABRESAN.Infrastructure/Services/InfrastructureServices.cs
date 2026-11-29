using System.Text.Json;
using System.Text.Json.Nodes;
using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Domain.Contracts;
using ABRESAN.Domain.Entities;
using ABRESAN.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ABRESAN.Infrastructure.Services;

public sealed class SystemDateTimeProvider : IDateTimeProvider
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed class AuditLogService : IAuditLogService
{
    private static readonly HashSet<string> SensitiveKeyFragments = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "secret", "token", "hash", "authorization", "apikey", "signingkey"
    };

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly AbresanDbContext _db;
    private readonly IDateTimeProvider _clock;
    private readonly ICurrentUserService _currentUser;

    public AuditLogService(AbresanDbContext db, IDateTimeProvider clock, ICurrentUserService currentUser)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
    }

    public async Task WriteAsync(AuditEntryInput entry, CancellationToken cancellationToken = default)
    {
        var audit = new AuditLog
        {
            ActorUserId = entry.OverrideActorUserId ?? _currentUser.UserId,
            ActorUsername = entry.OverrideActorUsername ?? _currentUser.Username,
            ActorRolesSnapshot = _currentUser.Roles.Count > 0 ? string.Join(",", _currentUser.Roles) : null,
            ActionType = entry.ActionType,
            EntityName = entry.EntityName,
            RecordId = entry.RecordId,
            OldValuesJson = SerializeRedacted(entry.OldValues),
            NewValuesJson = SerializeRedacted(entry.NewValues),
            Reason = entry.Reason,
            OccurredAtUtc = _clock.UtcNow,
            RequestId = string.IsNullOrWhiteSpace(_currentUser.RequestId) ? Guid.NewGuid().ToString("N") : _currentUser.RequestId,
            CorrelationId = _currentUser.CorrelationId,
            ClientIpAddress = _currentUser.ClientIpAddress,
            UserAgent = _currentUser.UserAgent,
            HttpMethod = _currentUser.HttpMethod,
            RequestPath = _currentUser.RequestPath,
            StatusCode = entry.StatusCode,
            IsSecurityEvent = entry.IsSecurityEvent
        };

        _db.AuditLogs.Add(audit);
        await _db.SaveChangesAsync(cancellationToken);
    }

    private static string? SerializeRedacted(object? value)
    {
        if (value is null)
        {
            return null;
        }

        var node = JsonSerializer.SerializeToNode(value, SerializerOptions);
        if (node is null)
        {
            return null;
        }

        RedactNode(node);
        return node.ToJsonString(SerializerOptions);
    }

    private static void RedactNode(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            var keys = obj.Select(kvp => kvp.Key).ToList();
            foreach (var key in keys)
            {
                if (SensitiveKeyFragments.Any(frag => key.Contains(frag, StringComparison.OrdinalIgnoreCase)))
                {
                    obj[key] = "[REDACTED]";
                }
                else if (obj[key] is { } child)
                {
                    RedactNode(child);
                }
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (var item in arr)
            {
                if (item is not null)
                {
                    RedactNode(item);
                }
            }
        }
    }
}

public sealed class PersonnelCodeGenerator : IPersonnelCodeGenerator
{
    private readonly AbresanDbContext _db;

    public PersonnelCodeGenerator(AbresanDbContext db)
    {
        _db = db;
    }

    public async Task<string> GenerateNextAsync(CancellationToken cancellationToken = default)
    {
        var nextValue = await _db.Database
            .SqlQueryRaw<long>("SELECT nextval('personnel_code_seq') AS \"Value\"")
            .SingleAsync(cancellationToken);

        return $"ABR-{nextValue:D5}";
    }
}

public sealed class DatabaseIdempotencyStore : IIdempotencyStore
{
    private readonly AbresanDbContext _db;
    private readonly IDateTimeProvider _clock;

    public DatabaseIdempotencyStore(AbresanDbContext db, IDateTimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<IdempotencySnapshot?> GetAsync(string key, string path, CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var record = await _db.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.IdempotencyKey == key && r.RequestPath == path && r.ExpiresAtUtc > now, cancellationToken);

        return record is null
            ? null
            : new IdempotencySnapshot(record.IdempotencyKey, record.RequestPath, record.RequestHash, record.ResponseStatusCode, record.ResponseBodyJson);
    }

    public async Task SaveAsync(IdempotencySnapshot snapshot, TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var existing = await _db.IdempotencyRecords
            .FirstOrDefaultAsync(r => r.IdempotencyKey == snapshot.IdempotencyKey && r.RequestPath == snapshot.RequestPath, cancellationToken);

        if (existing is not null)
        {
            return;
        }

        _db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            IdempotencyKey = snapshot.IdempotencyKey,
            RequestPath = snapshot.RequestPath,
            RequestHash = snapshot.RequestHash,
            ResponseStatusCode = snapshot.ResponseStatusCode,
            ResponseBodyJson = snapshot.ResponseBodyJson,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.Add(ttl)
        });

        await _db.SaveChangesAsync(cancellationToken);
    }
}
