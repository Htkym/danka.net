using Danka.NET.Domain.Common;

namespace Danka.NET.Domain.Maps;

public sealed class MapEditHistory
{
    private const int HistoryLimit = 100;
    private readonly double canvasWidth;
    private readonly double canvasHeight;
    private readonly List<IReadOnlyList<MapShapeDraft>> undo = [];
    private readonly List<IReadOnlyList<MapShapeDraft>> redo = [];
    private IReadOnlyList<MapShapeDraft> current;

    public MapEditHistory(double canvasWidth, double canvasHeight, IEnumerable<MapShapeDraft> initial)
    {
        ArgumentNullException.ThrowIfNull(initial);
        this.canvasWidth = canvasWidth;
        this.canvasHeight = canvasHeight;
        current = Array.AsReadOnly(initial.ToArray());
        Validate(current);
    }

    public IReadOnlyList<MapShapeDraft> Current => current;
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;

    public void Apply(IEnumerable<MapShapeDraft> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        var proposed = next.ToArray();
        Validate(proposed);
        InvalidateChangedVerification(proposed);
        if (current.SequenceEqual(proposed)) return;
        if (undo.Count == HistoryLimit) undo.RemoveAt(0);
        undo.Add(current);
        current = Array.AsReadOnly(proposed);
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
        var source = current.FirstOrDefault(shape => shape.ShapeId == sourceId);
        if (source is null) throw DomainValidation.Exception("MAP_SOURCE_NOT_FOUND", nameof(sourceId), "The source shape does not exist.");
        var bounds = new MapRectangle(source.Bounds.X + offset.X, source.Bounds.Y + offset.Y, source.Bounds.Width, source.Bounds.Height);
        var duplicate = new MapShapeDraft(newId, bounds, null, null, source.ZIndex);
        Apply(current.Append(duplicate));
    }

    private void InvalidateChangedVerification(MapShapeDraft[] proposed)
    {
        if (!proposed.Any(shape => shape.VerificationRecordId.HasValue)) return;
        var existing = current.ToDictionary(shape => shape.ShapeId);
        for (var index = 0; index < proposed.Length; index++)
        {
            var shape = proposed[index];
            if (shape.VerificationRecordId.HasValue &&
                (!existing.TryGetValue(shape.ShapeId, out var previous) || previous.Bounds != shape.Bounds ||
                 previous.BurialSpaceId != shape.BurialSpaceId || previous.VerificationRecordId != shape.VerificationRecordId))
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
        var ids = new HashSet<Guid>();
        var spaces = new HashSet<Guid>();
        foreach (var shape in shapes)
        {
            if (shape is null) { issues.Add(new("MAP_SHAPE_INVALID", nameof(shapes), "A shape is invalid.")); continue; }
            if (shape.ShapeId == Guid.Empty || !ids.Add(shape.ShapeId)) issues.Add(new("MAP_SHAPE_ID_DUPLICATE", nameof(shape.ShapeId), "Shape IDs must be unique and nonempty."));
            if (shape.BurialSpaceId is { } space && (space == Guid.Empty || !spaces.Add(space))) issues.Add(new("MAP_BURIAL_SPACE_DUPLICATE", nameof(shape.BurialSpaceId), "Burial-space links must be unique and nonempty."));
            issues.AddRange(shape.Bounds.Validate(canvasWidth, canvasHeight));
        }
        if (issues.Count != 0) throw new DomainValidationException(issues);
    }
}
