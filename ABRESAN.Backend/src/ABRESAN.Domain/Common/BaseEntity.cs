namespace ABRESAN.Domain.Common;

public abstract class BaseEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>
    /// Authoritative UTC creation timestamp set by the server.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// Authoritative UTC last modification timestamp set by the server.
    /// </summary>
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    /// <summary>
    /// PostgreSQL system column (xmin) mapped as optimistic concurrency token.
    /// </summary>
    public uint Version { get; set; }
}

public interface ISoftDeactivatable
{
    bool IsActive { get; set; }
}
