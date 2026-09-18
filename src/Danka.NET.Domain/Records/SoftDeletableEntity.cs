namespace Danka.NET.Domain.Records;

public abstract class SoftDeletableEntity : Entity
{
    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public Guid? DeletedByUserId { get; set; }
    public string? DeleteReason { get; set; }
}
