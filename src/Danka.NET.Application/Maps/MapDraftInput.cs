using System.Text.Json.Serialization;
using Danka.NET.Domain.Maps;
namespace Danka.NET.Application.Maps;
public sealed record MapDraftInput(double CanvasWidth, double CanvasHeight, IReadOnlyList<MapShapeDraft> Shapes,
    MapBackgroundInput? InternalBackground = null, MapBackgroundInput? VisitorBackground = null, Guid? VisitorBackgroundApprovalId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<MapMarkerDraft>? Markers = null);
