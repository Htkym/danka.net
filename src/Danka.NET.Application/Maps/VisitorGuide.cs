using Danka.NET.Domain.Maps;

namespace Danka.NET.Application.Maps;

/// <summary>Contains geometry and fixed-template options, with no ledger text or internal metadata.</summary>
public sealed record VisitorGuide(
    double CanvasWidth, double CanvasHeight,
    IReadOnlyList<VisitorGuideShape> Shapes, Guid SelectedShapeId,
    VisitorGuideBackground? Background = null,
    MapPoint? Entrance = null, MapPoint? ArrowStart = null, MapPoint? ArrowEnd = null,
    IReadOnlyList<FacilityMarker>? Markers = null, bool ZoomToSelection = false);
