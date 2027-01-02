using Danka.NET.Domain.Common;
using Danka.NET.Domain.Records;

namespace Danka.NET.Domain.Maps;

public sealed partial class MapEditHistory
{
    private const int HistoryLimit = 100;
    private readonly double canvasWidth;
    private readonly double canvasHeight;
    private sealed record Frame(IReadOnlyList<MapShapeDraft> Shapes, IReadOnlyList<MapMarkerDraft> Markers);
    private readonly List<Frame> undo = [];
    private readonly List<Frame> redo = [];
    private Frame current;

    public MapEditHistory(double canvasWidth, double canvasHeight, IEnumerable<MapShapeDraft> initial, IEnumerable<MapMarkerDraft>? markers = null)
    {
        ArgumentNullException.ThrowIfNull(initial);
        this.canvasWidth = canvasWidth;
        this.canvasHeight = canvasHeight;
        current = new(Array.AsReadOnly(initial.ToArray()), Array.AsReadOnly(markers?.ToArray() ?? []));
        Validate(Current);
        ValidateMarkers(Markers);
    }

    public IReadOnlyList<MapShapeDraft> Current => current.Shapes;
    public IReadOnlyList<MapMarkerDraft> Markers => current.Markers;
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;

    public void Apply(IEnumerable<MapShapeDraft> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        var proposed = next.ToArray();
        Validate(proposed);
        if (Current.Any(shape => shape.IsLocked))
        {
            var byId = proposed.ToDictionary(shape => shape.ShapeId);
            foreach (var shape in Current)
                if (shape.IsLocked && (!byId.TryGetValue(shape.ShapeId, out var edited) || (edited with { IsLocked = true }) != shape))
                    throw DomainValidation.Exception("MAP_SHAPE_LOCKED", nameof(Current), "Unlock the shape before editing it.");
        }
        InvalidateChangedVerification(proposed);
        if (!Current.SequenceEqual(proposed)) Push(new(Array.AsReadOnly(proposed), Markers));
    }

    public void ApplyMarkers(IEnumerable<MapMarkerDraft> markers)
    {
        var proposed = markers.ToArray();
        ValidateMarkers(proposed);
        if (!Markers.SequenceEqual(proposed)) Push(new(Current, Array.AsReadOnly(proposed)));
    }

    private void Push(Frame frame)
    {
        if (undo.Count == HistoryLimit) undo.RemoveAt(0);
        undo.Add(current);
        current = frame;
        redo.Clear();
    }

    public bool Undo()
    {
        if (!CanUndo) return false;
        redo.Add(current);
        current = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo) return false;
        undo.Add(current);
        current = redo[^1];
        redo.RemoveAt(redo.Count - 1);
        return true;
    }

    public void Duplicate(Guid sourceId, Guid newId, MapPoint offset)
    {
        if (sourceId == Guid.Empty || newId == Guid.Empty || sourceId == newId)
            throw DomainValidation.Exception("MAP_SHAPE_ID_INVALID", nameof(newId), "The duplicate shape ID is invalid.");
        if (!double.IsFinite(offset.X) || !double.IsFinite(offset.Y))
            throw DomainValidation.Exception("MAP_OFFSET_INVALID", nameof(offset), "The duplicate offset must be finite.");
        var source = Current.FirstOrDefault(shape => shape.ShapeId == sourceId);
        if (source is null) throw DomainValidation.Exception("MAP_SOURCE_NOT_FOUND", nameof(sourceId), "The source shape does not exist.");
        Apply(Current.Append(Copy(source, newId, offset)));
    }

    public IReadOnlyList<MapShapeDraft> Paste(IReadOnlyList<MapShapeDraft> copies, MapPoint offset)
    {
        if (copies.Count > 1000 - Current.Count) throw InvalidLayout();
        var pasted = copies.Select(shape => Copy(shape, Guid.NewGuid(), offset)).ToArray();
        Apply(Current.Concat(pasted));
        return pasted;
    }

    private static MapShapeDraft Copy(MapShapeDraft shape, Guid id, MapPoint offset) => shape with
    {
        ShapeId = id,
        Bounds = shape.Bounds with { X = shape.Bounds.X + offset.X, Y = shape.Bounds.Y + offset.Y },
        BurialSpaceId = null, VerificationRecordId = null, LocationNodeId = null, IsLocked = false
    };

    public void Swap(Guid firstId, Guid secondId)
    {
        var first = Current.FirstOrDefault(shape => shape.ShapeId == firstId);
        var second = Current.FirstOrDefault(shape => shape.ShapeId == secondId);
        if (firstId == secondId || first?.Role != MapShapeRole.Slot || second?.Role != MapShapeRole.Slot) throw InvalidLayout();
        Apply(Current.Select(shape => shape.ShapeId == firstId ? shape with { Bounds = second.Bounds }
            : shape.ShapeId == secondId ? shape with { Bounds = first.Bounds } : shape));
    }

    private void InvalidateChangedVerification(MapShapeDraft[] proposed)
    {
        if (!proposed.Any(shape => shape.VerificationRecordId.HasValue)) return;
        var existing = Current.ToDictionary(shape => shape.ShapeId);
        for (var index = 0; index < proposed.Length; index++)
        {
            var shape = proposed[index];
            if (shape.VerificationRecordId.HasValue &&
                (!existing.TryGetValue(shape.ShapeId, out var previous) || previous != shape))
                proposed[index] = shape with { VerificationRecordId = null };
        }
    }

    private void Validate(IReadOnlyList<MapShapeDraft> shapes)
    {
        var issues = new List<DomainIssue>();
        if (!double.IsFinite(canvasWidth) || canvasWidth <= 0)
            issues.Add(new("MAP_CANVAS_WIDTH_INVALID", nameof(canvasWidth), "The canvas width must be finite and positive."));
        if (!double.IsFinite(canvasHeight) || canvasHeight <= 0)
            issues.Add(new("MAP_CANVAS_HEIGHT_INVALID", nameof(canvasHeight), "The canvas height must be finite and positive."));
        if (shapes.Count > 1000) throw InvalidLayout();
        var ids = new HashSet<Guid>();
        var spaces = new HashSet<Guid>();
        foreach (var shape in shapes)
        {
            if (shape is null) { issues.Add(new("MAP_SHAPE_INVALID", nameof(shapes), "A shape is invalid.")); continue; }
            if (shape.ShapeId == Guid.Empty || !ids.Add(shape.ShapeId)) issues.Add(new("MAP_SHAPE_ID_DUPLICATE", nameof(shape.ShapeId), "Shape IDs must be unique and nonempty."));
            if (shape.BurialSpaceId is { } space && (space == Guid.Empty || !spaces.Add(space))) issues.Add(new("MAP_BURIAL_SPACE_DUPLICATE", nameof(shape.BurialSpaceId), "Burial-space links must be unique and nonempty."));
            if (!Enum.IsDefined(shape.Role) || !Enum.IsDefined(shape.StylePreset) || !ValidLabel(shape.LabelRaw)
                || shape.BurialSpaceId.HasValue && shape.Role != MapShapeRole.Slot
                || shape.LocationNodeId is { } location && (location == Guid.Empty || shape.Role != MapShapeRole.Structure))
                issues.Add(new("MAP_SHAPE_INVALID", nameof(shapes), "The shape role, link or label is invalid."));
            if (!shape.Bounds.Fits(canvasWidth, canvasHeight, shape.RotationDegrees, shape.Polygon))
                issues.Add(new("MAP_GEOMETRY_INVALID", nameof(shape.Bounds), "The complete shape must fit on the map."));
        }
        if (issues.Count != 0) throw new DomainValidationException(issues);
    }

    private static bool ValidLabel(string? value) => value is null || value.Length <= 256 && !value.Any(char.IsControl);

    private void ValidateMarkers(IReadOnlyList<MapMarkerDraft> markers)
    {
        var seen = new HashSet<Guid>();
        var canvas = new MapRectangle(0, 0, canvasWidth, canvasHeight);
        if (markers.Count > 1000 || markers.Any(marker => marker is null || marker.Id == Guid.Empty || !seen.Add(marker.Id)
            || !Enum.IsDefined(marker.Kind) || !ValidLabel(marker.LabelRaw) || !canvas.Contains(marker.Position)))
            throw DomainValidation.Exception("MAP_MARKER_INVALID", nameof(Markers), "Facility markers must have a known type, a unique ID and a position on the map.");
    }
}
