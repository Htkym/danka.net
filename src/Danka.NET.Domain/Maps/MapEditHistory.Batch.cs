using Danka.NET.Domain.Common;

namespace Danka.NET.Domain.Maps;

public enum MapAlignment { Left, Right, Top, Bottom, HorizontalSpacing, VerticalSpacing, HorizontalCenter, VerticalCenter, SameSize }

public sealed partial class MapEditHistory
{
    public void AddGrid(int rows, int columns, double gap, IReadOnlyList<Guid>? spaceIds) =>
        AddGrid(rows, columns, new(0, 0, canvasWidth, canvasHeight), spaceIds, false, 0, gap, null);

    public void AddGrid(int rows, int columns, MapRectangle frame, IReadOnlyList<Guid>? spaceIds,
        bool rightToLeft = false, double rotationDegrees = 0, IReadOnlyList<string>? labels = null) =>
        AddGrid(rows, columns, frame, spaceIds, rightToLeft, rotationDegrees,
            Math.Min(frame.Width / (columns + 1d), frame.Height / (rows + 1d)) * 0.1, labels);

    private void AddGrid(int rows, int columns, MapRectangle frame, IReadOnlyList<Guid>? spaceIds,
        bool rightToLeft, double rotationDegrees, double gap, IReadOnlyList<string>? labels)
    {
        var count = (long)rows * columns;
        if (rows < 1 || columns < 1 || count > 1000 - Current.Count || (spaceIds is not null && spaceIds.Count != count)
            || labels is not null && labels.Count != count || !double.IsFinite(gap) || gap < 0
            || !frame.Fits(canvasWidth, canvasHeight, rotationDegrees, null)) throw InvalidLayout();
        var width = (frame.Width - (columns + 1) * gap) / columns;
        var height = (frame.Height - (rows + 1) * gap) / rows;
        if (width <= 0 || height <= 0) throw InvalidLayout();
        var next = new List<MapShapeDraft>(Current);
        for (var i = 0; i < count; i++)
        {
            var column = rightToLeft ? columns - 1 - i % columns : i % columns;
            var x = frame.X + gap + column * (width + gap);
            var y = frame.Y + gap + i / columns * (height + gap);
            if (rotationDegrees != 0)
            {
                var center = frame.Rotate(new(x + width / 2, y + height / 2), rotationDegrees);
                x = center.X - width / 2;
                y = center.Y - height / 2;
            }
            next.Add(new(Guid.NewGuid(), new(x, y, Math.Min(width, canvasWidth - x), Math.Min(height, canvasHeight - y)),
                spaceIds?[i], null, next.Count, rotationDegrees, LabelRaw: labels?[i]));
        }
        Apply(next);
    }

    public void Align(IReadOnlySet<Guid> ids, MapAlignment alignment)
    {
        var horizontal = alignment is MapAlignment.Left or MapAlignment.Right or MapAlignment.HorizontalSpacing or MapAlignment.HorizontalCenter;
        var spacing = alignment is MapAlignment.HorizontalSpacing or MapAlignment.VerticalSpacing;
        if (!Enum.IsDefined(alignment) || ids.Count < (spacing ? 3 : 2)) throw InvalidLayout();
        var selected = Current.Where(shape => ids.Contains(shape.ShapeId)).Select(shape =>
        {
            var box = shape.VisualBounds();
            return (shape.ShapeId, Start: horizontal ? box.X : box.Y, Length: horizontal ? box.Width : box.Height);
        }).OrderBy(value => value.Start).ToArray();
        if (selected.Length != ids.Count) throw InvalidLayout();
        if (alignment == MapAlignment.SameSize)
        {
            var size = Current.First(shape => ids.Contains(shape.ShapeId)).Bounds;
            Apply(Current.Select(shape => ids.Contains(shape.ShapeId)
                ? shape with { Bounds = shape.Bounds with { Width = size.Width, Height = size.Height } } : shape));
            return;
        }
        var first = selected[0].Start;
        var last = selected.Max(value => value.Start + value.Length);
        var gap = (last - first - selected.Sum(value => value.Length)) / (selected.Length - 1);
        if (spacing && gap < 0) throw InvalidLayout();
        var offsets = new Dictionary<Guid, double>();
        var position = first;
        foreach (var value in selected)
        {
            var target = alignment switch
            {
                MapAlignment.Right or MapAlignment.Bottom => last - value.Length,
                MapAlignment.HorizontalCenter or MapAlignment.VerticalCenter => (first + last - value.Length) / 2,
                _ => position
            };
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
