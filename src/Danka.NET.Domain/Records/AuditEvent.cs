namespace Danka.NET.Domain.Records;

public sealed class AuditEvent
{
    public long Sequence { get; set; }
    public Guid Id { get; set; }
    public Guid? ActorUserId { get; set; }
    public ActorKind ActorKind { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public Guid OperationId { get; set; }
    public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    public string Action { get; set; } = "";
    public string? Reason { get; set; }
    public string BeforeAfterJson { get; set; } = "{}";
}
