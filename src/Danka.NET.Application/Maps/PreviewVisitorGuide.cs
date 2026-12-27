using Danka.NET.Domain.Maps;
using Zendiator;
namespace Danka.NET.Application.Maps;
public sealed record PreviewVisitorGuide(Guid RevisionId, Guid ShapeId, bool IncludeApprovedBackground = false,
    MapPoint? Entrance = null, MapPoint? ArrowStart = null, MapPoint? ArrowEnd = null,
    bool ZoomToSelection = false) : IQuery<VisitorGuidePreview>;
