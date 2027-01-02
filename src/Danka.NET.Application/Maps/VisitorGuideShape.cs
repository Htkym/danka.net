using Danka.NET.Domain.Maps;

namespace Danka.NET.Application.Maps;

public sealed record VisitorGuideShape(Guid Id, MapRectangle Bounds, double RotationDegrees = 0, MapPolygon? Polygon = null, string? AreaLabel = null);

public sealed record FacilityMarker(FacilityKind Kind, MapPoint Position)
{
    public static string Label(FacilityKind kind) => kind switch
    {
        FacilityKind.Entrance => "入口",
        FacilityKind.Path => "通路",
        FacilityKind.Stairs => "階段",
        FacilityKind.Water => "水場",
        FacilityKind.Parking => "駐車場",
        FacilityKind.SharedBurial => "合葬施設",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static FacilityMarker[] From(IReadOnlyList<MapMarkerDraft>? markers) =>
        markers?.Select(marker => new FacilityMarker(marker.Kind, marker.Position)).ToArray() ?? [];
}
