namespace CarRental.Core.Common;

/// <summary>Audit columns filled by the save interceptor. User ids are null for system actions (D9).</summary>
public interface IAuditable
{
    DateTimeOffset CreatedAt { get; set; }
    int? CreatedBy { get; set; }
    DateTimeOffset? UpdatedAt { get; set; }
    int? UpdatedBy { get; set; }
}

/// <summary>Soft delete marker (D8). A delete on such an entity is turned into an update by the interceptor.</summary>
public interface ISoftDelete
{
    bool IsDeleted { get; set; }
    DateTimeOffset? DeletedAt { get; set; }
    int? DeletedBy { get; set; }
}

/// <summary>Optimistic concurrency token (SQL Server rowversion, D7/D9).</summary>
public interface IHasRowVersion
{
    byte[] RowVersion { get; set; }
}

/// <summary>Base for every business entity, child tables included (D9, D47).</summary>
public abstract class BaseEntity<TId> : IAuditable, ISoftDelete, IHasRowVersion
    where TId : struct
{
    public TId Id { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public int? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public int? UpdatedBy { get; set; }

    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public int? DeletedBy { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
