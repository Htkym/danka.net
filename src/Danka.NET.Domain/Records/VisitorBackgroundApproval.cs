namespace Danka.NET.Domain.Records;

public sealed class VisitorBackgroundApproval : Entity
{
    public Guid MapDocumentId { get; set; }
    public Guid AssetId { get; set; }
    public string PlaintextSha256 { get; set; } = "";
    public string PlacementDigest { get; set; } = "";
    public ApprovalStatus Status { get; set; }
    public Guid ApprovedByUserId { get; set; }
    public DateTimeOffset ApprovedAtUtc { get; set; }
    public string? ReviewNoteRaw { get; set; }
}
