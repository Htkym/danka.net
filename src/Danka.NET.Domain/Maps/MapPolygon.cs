using Danka.NET.Domain.Common;

namespace Danka.NET.Domain.Maps;

public sealed record MapPolygon
{
    public const int MaxVertices = 64;
    public IReadOnlyList<MapPoint> Vertices { get; }

    public MapPolygon(IReadOnlyList<MapPoint> vertices)
    {
        if (vertices is not { Count: >= 3 and <= MaxVertices }) throw Invalid();
        var points = vertices.ToArray();
        if (points.Any(point => !double.IsFinite(point.X) || !double.IsFinite(point.Y) ||
            point.X is < 0 or > 1 || point.Y is < 0 or > 1) || points.Distinct().Count() != points.Length) throw Invalid();
        var area = 0d;
        for (var i = 0; i < points.Length; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Length];
            var next = points[(i + 2) % points.Length];
            if (Cross(a, b, next) == 0 && (OnEdge(a, b, next) || OnEdge(b, next, a))) throw Invalid();
            area += a.X * b.Y - a.Y * b.X;
            for (var j = i + 2; j < points.Length; j++)
            {
                if (i == 0 && j == points.Length - 1) continue;
                var c = points[j];
                var d = points[(j + 1) % points.Length];
                if (Intersects(a, b, c, d)) throw Invalid();
            }
        }
        if (Math.Abs(area) < 1e-12) throw Invalid();
        Vertices = Array.AsReadOnly(points);
    }

    public bool Equals(MapPolygon? other) => ReferenceEquals(this, other) || other is not null && Vertices.SequenceEqual(other.Vertices);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var point in Vertices) hash.Add(point);
        return hash.ToHashCode();
    }

    private static double Cross(MapPoint a, MapPoint b, MapPoint c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static bool OnEdge(MapPoint a, MapPoint b, MapPoint point) =>
        point.X >= Math.Min(a.X, b.X) && point.X <= Math.Max(a.X, b.X) && point.Y >= Math.Min(a.Y, b.Y) && point.Y <= Math.Max(a.Y, b.Y);

    private static bool Intersects(MapPoint a, MapPoint b, MapPoint c, MapPoint d)
    {
        var abC = Cross(a, b, c);
        var abD = Cross(a, b, d);
        var cdA = Cross(c, d, a);
        var cdB = Cross(c, d, b);
        return abC * abD < 0 && cdA * cdB < 0 || abC == 0 && OnEdge(a, b, c) || abD == 0 && OnEdge(a, b, d)
            || cdA == 0 && OnEdge(c, d, a) || cdB == 0 && OnEdge(c, d, b);
    }

    private static DomainValidationException Invalid() =>
        DomainValidation.Exception("MAP_POLYGON_INVALID", nameof(Vertices), "A polygon must enclose a simple area in the unit square.");
}
