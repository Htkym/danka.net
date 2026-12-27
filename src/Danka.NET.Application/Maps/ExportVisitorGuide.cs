using Danka.NET.Domain.Maps;
using Zendiator;

namespace Danka.NET.Application.Maps;

public sealed record ExportVisitorGuide(Guid RevisionId, Guid ShapeId, string Destination, bool IncludeApprovedBackground = false,
    MapPoint? Entrance = null, MapPoint? ArrowStart = null, MapPoint? ArrowEnd = null, bool GuideConfirmed = false,
    bool ZoomToSelection = false) : ICommand<VisitorGuideExportResult>
{
    public override string ToString() => nameof(ExportVisitorGuide);
}
