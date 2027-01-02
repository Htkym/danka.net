using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Maps;

internal static class MapContentDigest
{
    internal static string Revision(MapDraftInput content, AssetDescriptor? internalAsset, AssetDescriptor? visitorAsset)
    {
        var text = new StringBuilder("map-v1|");
        Append(text, content.CanvasWidth); Append(text, content.CanvasHeight);
        AppendBackground(text, content.InternalBackground, internalAsset?.PlaintextSha256);
        AppendBackground(text, content.VisitorBackground, visitorAsset?.PlaintextSha256);
        foreach (var shape in content.Shapes.OrderBy(value => value.ZIndex).ThenBy(value => value.ShapeId)) AppendShape(text, shape);
        if (content.Markers is { Count: > 0 } markers)
        {
            text.Append("markers|");
            foreach (var marker in markers.OrderBy(value => value.Id))
            {
                Append(text, marker.Id); Append(text, marker.Kind.ToString());
                Append(text, marker.Position.X); Append(text, marker.Position.Y);
                if (marker.LabelRaw is { } label) { text.Append("label|"); Append(text, label.Length); Append(text, label); }
            }
        }
        return Hash(text);
    }

    internal static string Evidence(MapDraftInput content, MapShapeDraft shape, AssetDescriptor? internalAsset)
    {
        var text = new StringBuilder("map-evidence-v1|");
        Append(text, content.CanvasWidth); Append(text, content.CanvasHeight);
        AppendBackground(text, content.InternalBackground, internalAsset?.PlaintextSha256);
        AppendShape(text, shape);
        return Hash(text);
    }

    internal static string VisitorPlacement(MapBackgroundInput background, string plaintextSha256, double canvasWidth, double canvasHeight)
    {
        var text = new StringBuilder("map-visitor-placement-v1|");
        Append(text, canvasWidth); Append(text, canvasHeight);
        AppendBackground(text, background, plaintextSha256);
        return Hash(text);
    }

    private static void AppendShape(StringBuilder text, MapShapeDraft shape)
    {
        Append(text, shape.ShapeId); Append(text, shape.Bounds.X); Append(text, shape.Bounds.Y);
        Append(text, shape.Bounds.Width); Append(text, shape.Bounds.Height); Append(text, shape.BurialSpaceId); Append(text, shape.ZIndex);
        var legacyRole = shape.BurialSpaceId is null ? MapShapeRole.Structure : MapShapeRole.Slot;
        if (shape.Role != legacyRole || shape.LocationNodeId.HasValue || shape.LabelRaw is not null || shape.IsLocked || shape.StylePreset != MapShapeStyle.Default)
        {
            text.Append("style|");
            Append(text, (int)shape.Role); Append(text, shape.LocationNodeId); Append(text, shape.LabelRaw?.Length ?? -1);
            Append(text, shape.LabelRaw); Append(text, shape.IsLocked ? 1 : 0); Append(text, (int)shape.StylePreset);
        }
        if (shape.RotationDegrees != 0 || shape.Polygon is not null)
        {
            text.Append("outline|");
            Append(text, shape.RotationDegrees);
            Append(text, shape.Polygon?.Vertices.Count ?? 0);
            foreach (var point in shape.Polygon?.Vertices ?? []) { Append(text, point.X); Append(text, point.Y); }
        }
    }

    private static void AppendBackground(StringBuilder text, MapBackgroundInput? background, string? plaintextSha256)
    {
        if (background is null) { text.Append("none|"); return; }
        Append(text, background.AssetId); Append(text, plaintextSha256); Append(text, background.Scale); Append(text, background.OffsetX); Append(text, background.OffsetY);
    }

    private static void Append(StringBuilder text, Guid? value) => text.Append(value?.ToString("D") ?? "null").Append('|');
    private static void Append(StringBuilder text, Guid value) => text.Append(value.ToString("D")).Append('|');
    private static void Append(StringBuilder text, string? value) => text.Append(value ?? "null").Append('|');
    private static void Append(StringBuilder text, int value) => text.Append(value.ToString(CultureInfo.InvariantCulture)).Append('|');
    private static void Append(StringBuilder text, double value) => text.Append((value == 0 ? 0 : value).ToString("R", CultureInfo.InvariantCulture)).Append('|');
    private static string Hash(StringBuilder text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
}
