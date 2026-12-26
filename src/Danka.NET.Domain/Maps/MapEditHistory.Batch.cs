using Danka.NET.Domain.Common;

namespace Danka.NET.Domain.Maps;

public enum MapAlignment { Left, Right, Top, Bottom, HorizontalSpacing, VerticalSpacing }

public sealed partial class MapEditHistory
{
    public void AddGrid(int rows, int columns, double gap, IReadOnlyList<Guid>? spaceIds)
    {
        var count = (long)rows * columns;
        if (rows < 1 || columns < 1 || count > 1000 - Current.Count || (spaceIds is not null && spaceIds.Count != count)
            || !double.IsFinite(gap) || gap < 0) throw InvalidLayout();
        var width = (canvasWidth - (columns + 1) * gap) / columns;
        var height = (canvasHeight - (rows + 1) * gap) / rows;
        if (width <= 0 || height <= 0) throw InvalidLayout();
        var next = new List<MapShapeDraft>(Current);
        for (var i = 0; i < count; i++)
        {
            var x = gap + i % columns * (width + gap);
            var y = gap + i / columns * (height + gap);
            next.Add(new(Guid.NewGuid(), new(x, y, Math.Min(width, canvasWidth - x), Math.Min(height, canvasHeight - y)), spaceIds?[i], null, next.Count));
        }
        Apply(next);
    }

    public void Align(IReadOnlySet<Guid> ids, MapAlignment alignment)
    {
        var horizontal = alignment is MapAlignment.Left or MapAlignment.Right or MapAlignment.HorizontalSpacing;
        var spacing = alignment is MapAlignment.HorizontalSpacing or MapAlignment.VerticalSpacing;
        if (!Enum.IsDefined(alignment) || ids.Count < (spacing ? 3 : 2)) throw InvalidLayout();
        var selected = Current.Where(shape => ids.Contains(shape.ShapeId)).Select(shape =>
        {
            var box = shape.VisualBounds();
            return (shape.ShapeId, Start: horizontal ? box.X : box.Y, Length: horizontal ? box.Width : box.Height);
        }).OrderBy(value => value.Start).ToArray();
        if (selected.Length != ids.Count) throw InvalidLayout();
        var first = selected[0].Start;
        var last = selected.Max(value => value.Start + value.Length);
        var gap = (last - first - selected.Sum(value => value.Length)) / (selected.Length - 1);
        if (spacing && gap < 0) throw InvalidLayout();
        var offsets = new Dictionary<Guid, double>();
        var position = first;
        foreach (var value in selected)
        {
            var target = alignment is MapAlignment.Right or MapAlignment.Bottom ? last - value.Length : position;
            offsets.Add(value.ShapeId, target - value.Start);
            if (spacing) position += gap + value.Length;
        }
        Apply(Current.Select(shape => !offsets.TryGetValue(shape.ShapeId, out var delta) ? shape : shape with
        {
            Bounds = horizontal ? shape.Bounds with { X = shape.Bounds.X + delta } : shape.Bounds with { Y = shape.Bounds.Y + delta }
        }));
    }

    private static DomainValidationException InvalidLayout() =>
        DomainValidation.Exception("MAP_LAYOUT_INVALID", nameof(Current), "The requested layout does not fit the current map.");
}
