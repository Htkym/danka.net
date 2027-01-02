using System.Collections;
using System.Numerics;
using Danka.NET.Domain.Maps;

namespace Danka.NET.UI.WinUI;

internal readonly record struct MapCamera(float Zoom, Vector2 Pan)
{
    public Matrix3x2 Transform => Matrix3x2.CreateScale(Zoom) * Matrix3x2.CreateTranslation(Pan);

    public Vector2 Screen(double x, double y) => Vector2.Transform(new((float)x, (float)y), Transform);

    public Vector2 World(Vector2 point)
    {
        if (Zoom <= 0 || !float.IsFinite(Zoom)) throw new InvalidOperationException();
        return (point - Pan) / Zoom;
    }

    public MapCamera ZoomAt(Vector2 anchor, float factor)
    {
        var zoom = Math.Clamp(Zoom * factor, 0.0001f, 64f);
        return new(zoom, anchor - World(anchor) * zoom);
    }

    public static MapCamera Fit(Vector2 view, MapRectangle bounds, float padding = 24)
    {
        var area = Vector2.Max(Vector2.One, view - new Vector2(padding * 2));
        var zoom = Math.Clamp(Math.Min(area.X / bounds.Width, area.Y / bounds.Height), 0.0001, 64);
        var center = new Vector2((float)(bounds.X + bounds.Width / 2), (float)(bounds.Y + bounds.Height / 2));
        return new((float)zoom, view / 2 - center * (float)zoom);
    }

    public float GridStep => 10 * MathF.Pow(2, MathF.Ceiling(MathF.Log2(16 / (10 * Zoom))));
}

internal sealed class MapShapeIndex
{
    private const int Resolution = 16;
    private readonly BitArray?[,] cells = new BitArray?[Resolution, Resolution];
    private readonly BitArray visible;
    private readonly MapShapeDraft[] ordered;
    private readonly MapShapeDraft[] buffer;
    private readonly Dictionary<Guid, MapShapeDraft> shapes;
    private readonly Dictionary<Guid, (MapRectangle Visual, MapRectangle Label)> contours = [];
    private readonly double width, height;
    public IReadOnlyList<MapShapeDraft> Source { get; }

    public MapShapeIndex(IReadOnlyList<MapShapeDraft> source, double width, double height)
    {
        Source = source;
        this.width = width;
        this.height = height;
        ordered = source.OrderBy(shape => shape.ZIndex).ToArray();
        shapes = source.ToDictionary(shape => shape.ShapeId);
        buffer = new MapShapeDraft[ordered.Length];
        visible = new(ordered.Length);
        for (var i = 0; i < ordered.Length; i++)
        {
            var shape = ordered[i];
            var box = shape.VisualBounds();
            if (shape.Polygon is not null || shape.RotationDegrees != 0)
                contours[shape.ShapeId] = (box, shape.Polygon is null ? box : shape.Bounds.LabelBounds(shape.RotationDegrees, shape.Polygon));
            for (var x = Cell(box.X, width); x <= Cell(box.X + box.Width, width); x++)
                for (var y = Cell(box.Y, height); y <= Cell(box.Y + box.Height, height); y++)
                    (cells[x, y] ??= new(ordered.Length))[i] = true;
        }
    }

    public MapShapeDraft? Find(Guid? id) => id is { } key ? shapes.GetValueOrDefault(key) : null;

    public MapRectangle VisibleBounds(MapShapeDraft shape, MapRectangle box, bool label = false)
    {
        if (!contours.TryGetValue(shape.ShapeId, out var contour)) return box;
        if (box.Width != shape.Bounds.Width || box.Height != shape.Bounds.Height)
            return label ? box.LabelBounds(shape.RotationDegrees, shape.Polygon) : box.VisualBounds(shape.RotationDegrees, shape.Polygon);
        var bounds = label ? contour.Label : contour.Visual;
        if (box == shape.Bounds) return bounds;
        return bounds with { X = bounds.X + box.X - shape.Bounds.X, Y = bounds.Y + box.Y - shape.Bounds.Y };
    }

    public MapShapeDraft? Hit(MapCamera camera, Vector2 pointer, Func<MapShapeDraft, bool>? include = null, bool includeLocked = false)
    {
        var point = camera.World(pointer);
        var cell = cells[Cell(point.X, width), Cell(point.Y, height)];
        if (cell is null) return null;
        for (var i = ordered.Length - 1; i >= 0; i--)
            if (cell[i] && (includeLocked || !ordered[i].IsLocked) && include?.Invoke(ordered[i]) != false
                && ordered[i].Contains(new(point.X, point.Y))) return ordered[i];
        return null;
    }

    public HashSet<Guid> Enclosed(MapCamera camera, Vector2 start, Vector2 end, Func<MapShapeDraft, bool>? include = null)
    {
        var first = camera.World(Vector2.Min(start, end));
        var last = camera.World(Vector2.Max(start, end));
        var range = new MapRectangle(first.X, first.Y, last.X - first.X, last.Y - first.Y);
        var matches = new HashSet<Guid>();
        foreach (var shape in ordered)
        {
            if (shape.IsLocked || include?.Invoke(shape) == false) continue;
            var box = VisibleBounds(shape, shape.Bounds);
            if (range.Contains(new(box.X, box.Y)) && range.Contains(new(box.X + box.Width, box.Y + box.Height))) matches.Add(shape.ShapeId);
        }
        return matches;
    }

    public ReadOnlySpan<MapShapeDraft> InView(MapCamera camera, Vector2 size, IReadOnlySet<Guid>? dragging)
    {
        var first = camera.World(Vector2.Zero);
        var last = camera.World(size);
        var left = Cell(first.X, width);
        var right = Cell(last.X, width);
        var top = Cell(first.Y, height);
        var bottom = Cell(last.Y, height);
        if (left == 0 && top == 0 && right == Resolution - 1 && bottom == Resolution - 1) return ordered;
        visible.SetAll(false);
        for (var x = left; x <= right; x++)
            for (var y = top; y <= bottom; y++)
                if (cells[x, y] is { } cell) visible.Or(cell);
        var count = 0;
        for (var i = 0; i < ordered.Length; i++)
            if (visible[i] || dragging?.Contains(ordered[i].ShapeId) == true) buffer[count++] = ordered[i];
        return buffer.AsSpan(0, count);
    }

    private static int Cell(double value, double extent) => (int)Math.Clamp(value / extent * Resolution, 0, Resolution - 1);
}

[Flags]
internal enum MapHandle { Move = 0, Left = 1, Right = 2, Top = 4, Bottom = 8, Rotate = 16 }

internal readonly record struct MapPlacement(MapRectangle Bounds, double? GuideX = null, double? GuideY = null);

internal static class MapGeometry
{
    public static readonly MapHandle[] Handles =
    [
        MapHandle.Left | MapHandle.Top, MapHandle.Top, MapHandle.Right | MapHandle.Top,
        MapHandle.Right, MapHandle.Right | MapHandle.Bottom, MapHandle.Bottom,
        MapHandle.Left | MapHandle.Bottom, MapHandle.Left, MapHandle.Rotate
    ];

    public static Vector2 HandlePoint(MapCamera camera, MapRectangle box, MapHandle handle, double angle = 0)
    {
        var point = box.Rotate(handle == MapHandle.Rotate
            ? new(box.X + box.Width / 2, box.Y - 20 / camera.Zoom)
            : new(box.X + box.Width * Edge(handle, MapHandle.Left, MapHandle.Right),
                box.Y + box.Height * Edge(handle, MapHandle.Top, MapHandle.Bottom)), angle);
        return camera.Screen(point.X, point.Y);
    }

    private static double Edge(MapHandle handle, MapHandle start, MapHandle end) =>
        (handle & start) != 0 ? 0 : (handle & end) != 0 ? 1 : 0.5;

    public static MapHandle HitHandle(MapCamera camera, MapRectangle box, Vector2 point, double angle = 0)
    {
        var nearest = MapHandle.Move;
        var distance = 8f * 8f;
        foreach (var handle in Handles)
        {
            var delta = Vector2.DistanceSquared(HandlePoint(camera, box, handle, angle), point);
            if (delta > distance) continue;
            distance = delta;
            nearest = handle;
        }
        return nearest;
    }

    public static double Rotation(MapCamera camera, MapRectangle box, Vector2 point, bool snap)
    {
        var delta = point - camera.Screen(box.X + box.Width / 2, box.Y + box.Height / 2);
        var degrees = double.Atan2Pi(delta.X, -delta.Y) * 180;
        if (snap) degrees = Math.Round(degrees / 15) * 15;
        return (degrees + 360) % 360;
    }

    public static MapMarkerDraft? HitMarker(MapCamera camera, Vector2 point, IReadOnlyList<MapMarkerDraft> markers)
    {
        for (var i = markers.Count - 1; i >= 0; i--)
        {
            var marker = markers[i];
            if (Vector2.DistanceSquared(camera.Screen(marker.Position.X, marker.Position.Y), point) <= 14 * 14)
                return marker;
        }
        return null;
    }

    public static int HitVertex(MapCamera camera, MapShapeDraft shape, Vector2 point)
    {
        var points = shape.Bounds.Outline(shape.RotationDegrees, shape.Polygon);
        var selected = -1;
        var distance = 8f * 8f;
        for (var i = 0; i < points.Length; i++)
        {
            var delta = Vector2.DistanceSquared(camera.Screen(points[i].X, points[i].Y), point);
            if (delta > distance) continue;
            distance = delta;
            selected = i;
        }
        return selected;
    }

    public static MapPoint Vertex(MapCamera camera, MapShapeDraft shape, Vector2 point)
    {
        var world = camera.World(point);
        var box = shape.Bounds;
        var local = box.Rotate(new(world.X, world.Y), -shape.RotationDegrees);
        return new(Math.Clamp((local.X - box.X) / box.Width, 0, 1), Math.Clamp((local.Y - box.Y) / box.Height, 0, 1));
    }

    public static int CursorAxis(MapHandle handle, double angle)
    {
        var axis = handle switch
        {
            MapHandle.Left or MapHandle.Right => 0,
            (MapHandle.Left | MapHandle.Top) or (MapHandle.Right | MapHandle.Bottom) => 1,
            MapHandle.Top or MapHandle.Bottom => 2,
            _ => 3
        };
        return (axis + (int)Math.Floor((angle + 22.5) / 45)) % 4;
    }

    public static MapPlacement Drag(MapShapeDraft shape, MapHandle handle, Vector2 delta, double width, double height,
        double step = 0, double tolerance = 0, IReadOnlyList<MapShapeDraft>? neighbors = null, IReadOnlySet<Guid>? moving = null)
    {
        if (shape.IsLocked || handle == MapHandle.Rotate) return new(shape.Bounds);
        if (neighbors is null || tolerance <= 0) return DragCore(shape, handle, delta, width, height, step, tolerance);

        var raw = DragCore(shape, handle, delta, width, height, 0, 0);
        var bounds = raw.Bounds.VisualBounds(shape.RotationDegrees, shape.Polygon);
        var x = new Guide(bounds.X, bounds.Width, handle, MapHandle.Left, MapHandle.Right, tolerance);
        var y = new Guide(bounds.Y, bounds.Height, handle, MapHandle.Top, MapHandle.Bottom, tolerance);
        for (var i = 0; i < neighbors.Count; i++)
        {
            var other = neighbors[i];
            if (other.ShapeId == shape.ShapeId || moving?.Contains(other.ShapeId) == true) continue;
            var target = other.VisualBounds();
            x.Consider(target.X, target.Width);
            y.Consider(target.Y, target.Height);
        }

        var grid = DragCore(shape, handle, delta, width, height, step, tolerance);
        if (x.Line is null && y.Line is null) return grid;
        var snapped = DragCore(shape, handle, delta + new Vector2((float)x.Shift, (float)y.Shift), width, height, 0, 0);
        var result = snapped.Bounds;
        if (shape.RotationDegrees == 0)
        {
            if (x.Line is null) result = result with { X = grid.Bounds.X, Width = grid.Bounds.Width };
            if (y.Line is null) result = result with { Y = grid.Bounds.Y, Height = grid.Bounds.Height };
        }
        var visual = result.VisualBounds(shape.RotationDegrees, shape.Polygon);
        return new(result, x.Visible(visual.X, visual.Width, grid.GuideX), y.Visible(visual.Y, visual.Height, grid.GuideY));
    }

    private struct Guide(double start, double length, MapHandle handle, MapHandle near, MapHandle far, double tolerance)
    {
        public double? Line { get; private set; }
        public double Shift { get; private set; }

        public void Consider(double other, double size)
        {
            if (handle != MapHandle.Move && (handle & (near | far)) == 0) return;
            Check(other);
            Check(other + size / 2);
            Check(other + size);
        }

        private void Check(double line)
        {
            if (handle == MapHandle.Move || (handle & near) != 0) Match(line, start);
            if (handle == MapHandle.Move || (handle & far) != 0) Match(line, start + length);
            if (handle == MapHandle.Move) Match(line, start + length / 2);
        }

        private void Match(double line, double edge)
        {
            var shift = line - edge;
            if (Math.Abs(shift) <= tolerance && (Line is null || Math.Abs(shift) < Math.Abs(Shift)))
                (Line, Shift) = (line, shift);
        }

        public readonly double? Visible(double position, double size, double? grid)
        {
            if ((Line ?? grid) is not { } line) return null;
            return Math.Abs(line - position) < 0.001 || Math.Abs(line - position - size) < 0.001 ||
                Math.Abs(line - position - size / 2) < 0.001 ? line : null;
        }
    }

    private static MapPlacement DragCore(MapShapeDraft shape, MapHandle handle, Vector2 delta, double width, double height,
        double step, double tolerance)
    {
        var box = shape.Bounds;
        if (shape.RotationDegrees == 0) return Drag(box, handle, delta, width, height, step, tolerance);
        if (handle == MapHandle.Move)
        {
            var visual = shape.VisualBounds();
            var next = Drag(box, handle, delta, width, height, step, tolerance).Bounds;
            return new(box with
            {
                X = box.X + Math.Clamp(next.X - box.X, -visual.X, width - visual.X - visual.Width),
                Y = box.Y + Math.Clamp(next.Y - box.Y, -visual.Y, height - visual.Y - visual.Height)
            });
        }
        var (sin, cos) = double.SinCosPi(shape.RotationDegrees / 180);
        var local = new Vector2((float)(delta.X * cos + delta.Y * sin), (float)(delta.Y * cos - delta.X * sin));
        var resized = Drag(box, handle, local, width, height).Bounds;
        var center = box.Rotate(new(resized.X + resized.Width / 2, resized.Y + resized.Height / 2), shape.RotationDegrees);
        var result = resized with { X = center.X - resized.Width / 2, Y = center.Y - resized.Height / 2 };
        return new(result.Fits(width, height, shape.RotationDegrees, shape.Polygon) ? result : box);
    }

    public static MapPlacement Drag(MapRectangle box, MapHandle handle, Vector2 delta, double width, double height,
        double step = 0, double tolerance = 0)
    {
        var (x, w, guideX) = Axis(box.X, box.Width, delta.X, width, MapHandle.Left, MapHandle.Right);
        var (y, h, guideY) = Axis(box.Y, box.Height, delta.Y, height, MapHandle.Top, MapHandle.Bottom);
        return new(new(x, y, w, h), guideX, guideY);

        (double, double, double?) Axis(double start, double length, double change, double limit, MapHandle near, MapHandle far)
        {
            if (change == 0 || handle != MapHandle.Move && (handle & (near | far)) == 0)
                return (start, length, null);
            var end = start + length;
            var minimum = Math.Min(1, length);
            var moveFar = (handle & far) != 0;
            var value = (moveFar ? end : start) + change;
            var snap = step > 0 ? Math.Round(value / step) * step : double.NaN;
            if (Math.Abs(snap - value) <= tolerance) value = snap;
            if (handle == MapHandle.Move)
                start = Math.Clamp(value, 0, Math.Max(0, limit - length));
            else if (moveFar)
                length = Math.Clamp(value, start + minimum, limit) - start;
            else
            {
                start = Math.Clamp(value, 0, Math.Max(0, end - minimum));
                length = end - start;
            }
            return (start, length, (moveFar ? start + length : start) == snap ? snap : null);
        }
    }
}
