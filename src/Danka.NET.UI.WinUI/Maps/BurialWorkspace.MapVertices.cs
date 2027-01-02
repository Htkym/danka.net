using Danka.NET.Domain.Common;
using Danka.NET.Domain.Maps;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private bool mapEditVertices;
    private int mapVertex;
    private bool EditingVertices => MapEditable && mapEditVertices && mapTab == 0 && mapSelected.Count == 1 && MapShape?.Polygon is not null;

    private Element ContourPanel(MapShapeDraft shape)
    {
        var polygon = shape.Polygon;
        return VStack(8,
            MapNumber("MapRotation", "回転角度（度）", shape.RotationDegrees, degrees =>
            {
                if (MapShape is { } current && current.ShapeId == shape.ShapeId)
                    ChangeMapShape(current with { RotationDegrees = (degrees % 360 + 360) % 360 });
            }),
            polygon is null && MapEditable ? Toolbar(
                Btn("MapPolygon", "頂点を編集", () => SetContour(shape, [new(0, 0), new(1, 0), new(1, 1), new(0, 1)])),
                Btn("MapPolygonL", "L字にする", () => SetContour(shape,
                    [new(0, 0), new(1, 0), new(1, 0.5), new(0.5, 0.5), new(0.5, 1), new(0, 1)]))) : null,
            polygon is not null && MapEditable ? Toolbar(
                Btn("MapVertexToggle", EditingVertices ? "頂点編集を終了" : "頂点を編集", () =>
                {
                    mapEditVertices = !mapEditVertices;
                    Changed();
                }),
                Btn("MapRectangle", "長方形に戻す", () =>
                {
                    if (MapShape != shape) return;
                    mapEditVertices = false;
                    ChangeMapShape(shape with { Polygon = null });
                })) : null,
            EditingVertices && polygon is not null ? VertexPanel(shape, polygon) : null);
    }

    private Element VertexPanel(MapShapeDraft shape, MapPolygon polygon)
    {
        var points = polygon.Vertices;
        var index = Math.Clamp(mapVertex, 0, points.Count - 1);
        var point = points[index];
        return VStack(8,
            Choice("MapVertex", "頂点", Enumerable.Range(0, points.Count).ToArray(), index, i => $"頂点 {i + 1}",
                i => { mapVertex = i; Changed(); }),
            HStack(8,
                MapNumber("MapVertexX", "横位置（%）", point.X * 100, x => EditVertex(shape, index, p => p with { X = x / 100 })),
                MapNumber("MapVertexY", "縦位置（%）", point.Y * 100, y => EditVertex(shape, index, p => p with { Y = y / 100 }))),
            Toolbar(
                Btn("MapVertexAdd", "次の辺に頂点を追加", () =>
                {
                    var next = points[(index + 1) % points.Count];
                    var updated = points.ToList();
                    updated.Insert(index + 1, new((point.X + next.X) / 2, (point.Y + next.Y) / 2));
                    SetContour(shape, updated.ToArray(), index + 1);
                }, points.Count < MapPolygon.MaxVertices),
                Btn("MapVertexRemove", "頂点を削除", () => SetContour(shape,
                    points.Where((_, i) => i != index).ToArray(), Math.Max(0, index - 1)), points.Count > 3)));
    }

    private void EditVertex(MapShapeDraft shape, int index, Func<MapPoint, MapPoint> edit)
    {
        if (MapShape is not { Polygon: { } polygon } current || current.ShapeId != shape.ShapeId || index < 0 || index >= polygon.Vertices.Count) return;
        var vertices = polygon.Vertices.ToArray();
        vertices[index] = edit(vertices[index]);
        SetContour(current, vertices, index);
    }

    private void SetContour(MapShapeDraft shape, MapPoint[] vertices, int selected = 0)
    {
        if (!MapEditable || MapShape != shape) return;
        try
        {
            var polygon = new MapPolygon(vertices);
            mapEditVertices = true;
            mapVertex = selected;
            ChangeMapShape(shape with { Polygon = polygon });
        }
        catch (DomainValidationException)
        {
            Error = "頂点は0～100%で指定し、辺の交差や頂点の重なりを避けてください。";
            Changed();
        }
    }
}
