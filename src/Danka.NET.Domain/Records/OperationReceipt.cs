namespace Danka.NET.Domain.Records;

public sealed class OperationReceipt
{
    public Guid OperationId { get; set; }
    public Guid ActorUserId { get; set; }
    public string OperationKind { get; set; } = "";
    public string RequestDigest { get; set; } = "";
    public string ResultReferenceJson { get; set; } = "{}";
    public DateTimeOffset CommittedAtUtc { get; set; }
}
