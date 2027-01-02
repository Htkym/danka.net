using System.Text.Json.Serialization;
using Danka.NET.Domain.Records;

namespace Danka.NET.Domain.Maps;

public sealed record MapShapeDraft(Guid ShapeId, MapRectangle Bounds, Guid? BurialSpaceId, Guid? VerificationRecordId, int ZIndex,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double RotationDegrees = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MapPolygon? Polygon = null,
    MapShapeRole Role = MapShapeRole.Slot, Guid? LocationNodeId = null, string? LabelRaw = null,
    bool IsLocked = false, MapShapeStyle StylePreset = MapShapeStyle.Default)
{
    public MapRectangle VisualBounds() => Bounds.VisualBounds(RotationDegrees, Polygon);

    public bool Contains(MapPoint point)
    {
        point = Bounds.Rotate(point, -RotationDegrees);
        if (!Bounds.Contains(point)) return false;
        if (Polygon is null) return true;
        var x = (point.X - Bounds.X) / Bounds.Width;
        var y = (point.Y - Bounds.Y) / Bounds.Height;
        var inside = false;
        var a = Polygon.Vertices[^1];
        foreach (var b in Polygon.Vertices)
        {
            if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            a = b;
        }
        return inside;
    }
}
