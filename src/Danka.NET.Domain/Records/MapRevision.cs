namespace Danka.NET.Domain.Records;

public sealed class MapRevision : Entity
{
    public const string CurrentSchemaVersion = "3";
    public List<MapFacility> Facilities { get; } = [];
    public Guid MapDocumentId { get; set; }
    public int Version { get; set; }
    public Guid? BaseRevisionId { get; set; }
    public MapRevisionStatus Status { get; set; }
    public string SchemaVersion { get; set; } = "1";
    public string ContentDigest { get; set; } = "";
    public double CanvasWidth { get; set; }
    public double CanvasHeight { get; set; }
    public CoordinateUnit CoordinateUnit { get; set; }
    public Guid? InternalBackgroundAssetId { get; set; }
    public double InternalBackgroundScale { get; set; } = 1;
    public double InternalBackgroundOffsetX { get; set; }
    public double InternalBackgroundOffsetY { get; set; }
    public Guid? VisitorBackgroundAssetId { get; set; }
    public Guid? VisitorBackgroundApprovalId { get; set; }
    public double VisitorBackgroundScale { get; set; } = 1;
    public double VisitorBackgroundOffsetX { get; set; }
    public double VisitorBackgroundOffsetY { get; set; }
    public string? PublicationNoteRaw { get; set; }
    public Guid? PublishedByUserId { get; set; }
    public DateTimeOffset? PublishedAtUtc { get; set; }
}
