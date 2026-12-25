using System.Numerics;
using Danka.NET.Domain.Maps;

namespace Danka.NET.UI.WinUI;

internal readonly record struct MapCamera(float Zoom, Vector2 Pan)
{
    public Matrix3x2 Transform => Matrix3x2.CreateScale(Zoom) * Matrix3x2.CreateTranslation(Pan);

    public Vector2 Screen(double x, double y) => Vector2.Transform(new((float)x, (float)y), Transform);

    public Vector2 World(Vector2 point)
    {
        if (!Matrix3x2.Invert(Transform, out var inverse)) throw new InvalidOperationException();
        return Vector2.Transform(point, inverse);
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

[Flags]
internal enum MapHandle { Move = 0, Left = 1, Right = 2, Top = 4, Bottom = 8 }

internal readonly record struct MapPlacement(MapRectangle Bounds, double? GuideX = null, double? GuideY = null);

internal static class MapGeometry
{
    public static readonly MapHandle[] Handles =
    [
        MapHandle.Left | MapHandle.Top, MapHandle.Top, MapHandle.Right | MapHandle.Top,
        MapHandle.Right, MapHandle.Right | MapHandle.Bottom, MapHandle.Bottom,
        MapHandle.Left | MapHandle.Bottom, MapHandle.Left
    ];

    public static Vector2 HandlePoint(MapCamera camera, MapRectangle box, MapHandle handle) =>
        camera.Screen(box.X + box.Width * Edge(handle, MapHandle.Left, MapHandle.Right),
            box.Y + box.Height * Edge(handle, MapHandle.Top, MapHandle.Bottom));

    private static double Edge(MapHandle handle, MapHandle start, MapHandle end) =>
        (handle & start) != 0 ? 0 : (handle & end) != 0 ? 1 : 0.5;

    public static MapHandle HitHandle(MapCamera camera, MapRectangle box, Vector2 point)
    {
        var nearest = MapHandle.Move;
        var distance = 8f * 8f;
        foreach (var handle in Handles)
        {
            var delta = Vector2.DistanceSquared(HandlePoint(camera, box, handle), point);
            if (delta > distance) continue;
            distance = delta;
            nearest = handle;
        }
        return nearest;
    }

    public static MapShapeDraft? HitShape(MapCamera camera, IReadOnlyList<MapShapeDraft> shapes, Vector2 point)
    {
        var world = camera.World(point);
        MapShapeDraft? selected = null;
        foreach (var shape in shapes)
        {
            var box = shape.Bounds;
            if (world.X >= box.X && world.X <= box.X + box.Width && world.Y >= box.Y && world.Y <= box.Y + box.Height &&
                (selected is null || shape.ZIndex >= selected.ZIndex))
                selected = shape;
        }
        return selected;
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
