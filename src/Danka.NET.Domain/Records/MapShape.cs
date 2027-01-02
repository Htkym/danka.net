using Danka.NET.Domain.Maps;

namespace Danka.NET.Domain.Records;

public sealed class MapShape
{
    public Guid MapRevisionId { get; set; }
    public Guid ShapeId { get; set; }
    public ShapeKind ShapeKind { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double RotationDegrees { get; set; }
    public MapPolygon? Polygon { get; set; }
    public Guid? BurialSpaceId { get; set; }
    public Guid? VerificationRecordId { get; set; }
    public MapShapeRole Role { get; set; } = MapShapeRole.Slot;
    public Guid? LocationNodeId { get; set; }
    public string? LabelRaw { get; set; }
    public bool IsLocked { get; set; }
    public MapShapeStyle StylePreset { get; set; }
    public int DisplayOrder { get; set; }
}
