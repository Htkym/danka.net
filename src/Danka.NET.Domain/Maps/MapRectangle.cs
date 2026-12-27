using Danka.NET.Domain.Common;

namespace Danka.NET.Domain.Maps;

public readonly record struct MapRectangle(double X, double Y, double Width, double Height)
{
    private static readonly MapPoint[] Corners = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];

    public MapPoint Rotate(MapPoint point, double degrees)
    {
        if (degrees == 0) return point;
        var x = X + Width / 2;
        var y = Y + Height / 2;
        var (sin, cos) = double.SinCosPi(degrees / 180);
        return new(x + (point.X - x) * cos - (point.Y - y) * sin, y + (point.X - x) * sin + (point.Y - y) * cos);
    }

    public MapPoint[] Outline(double degrees, MapPolygon? polygon)
    {
        var points = polygon?.Vertices ?? Corners;
        var outline = new MapPoint[points.Count];
        for (var i = 0; i < points.Count; i++)
            outline[i] = Rotate(new(X + points[i].X * Width, Y + points[i].Y * Height), degrees);
        return outline;
    }

    public bool Contains(MapPoint point) => point.X >= X && point.X <= X + Width && point.Y >= Y && point.Y <= Y + Height;

    public MapRectangle Surroundings(double canvasWidth, double canvasHeight)
    {
        var width = Math.Clamp(Width * 3, canvasWidth / 5, canvasWidth);
        var height = Math.Clamp(Height * 3, canvasHeight / 5, canvasHeight);
        return new(Math.Clamp(X + (Width - width) / 2, 0, canvasWidth - width),
            Math.Clamp(Y + (Height - height) / 2, 0, canvasHeight - height), width, height);
    }

    public MapRectangle VisualBounds(double degrees, MapPolygon? polygon)
    {
        if (degrees == 0 && polygon is null) return this;
        var points = Outline(degrees, polygon);
        var left = points.Min(p => p.X);
        var top = points.Min(p => p.Y);
        return new(left, top, points.Max(p => p.X) - left, points.Max(p => p.Y) - top);
    }

    public MapRectangle LabelBounds(double degrees, MapPolygon? polygon)
    {
        if (polygon is null) return VisualBounds(degrees, null);
        var points = Outline(degrees, polygon);
        var levels = points.Select(point => point.Y).Distinct().Order().ToArray();
        var ends = new List<(double X, double Slope)>();
        var best = default(MapRectangle);
        var score = 0d;
        for (var i = 1; i < levels.Length; i++)
        {
            var y = (levels[i - 1] + levels[i]) / 2;
            ends.Clear();
            var a = points[^1];
            foreach (var b in points)
            {
                if ((a.Y > y) != (b.Y > y))
                {
                    var slope = (b.X - a.X) / (b.Y - a.Y);
                    ends.Add((a.X + slope * (y - a.Y), Math.Abs(slope)));
                }
                a = b;
            }
            ends.Sort();
            for (var j = 1; j < ends.Count; j += 2)
            {
                var (left, leftSlope) = ends[j - 1];
                var (right, rightSlope) = ends[j];
                const double labelAspect = 2.5;
                var taper = (leftSlope + rightSlope) / 2;
                var height = levels[i] - levels[i - 1];
                if (taper > 0) height = Math.Min(height, (right - left) / (labelAspect + taper));
                var width = right - left - taper * height;
                var weight = Math.Min(width, labelAspect * height);
                if (weight < score || weight == score && width <= best.Width) continue;
                best = new(left + leftSlope * height / 2, y - height / 2, width, height);
                score = weight;
            }
        }
        return best;
    }

    public bool Fits(double width, double height, double degrees, MapPolygon? polygon) =>
        double.IsFinite(degrees) && degrees is >= 0 and < 360 && Validate(width, height).Count == 0 &&
        (degrees == 0 || VisualBounds(degrees, polygon).Validate(width, height).Count == 0);

    public IReadOnlyList<DomainIssue> Validate(double canvasWidth, double canvasHeight)
    {
        var issues = new List<DomainIssue>();
        if (!double.IsFinite(canvasWidth) || canvasWidth <= 0) Add("MAP_CANVAS_WIDTH_INVALID", nameof(canvasWidth), "The canvas width must be finite and positive.");
        if (!double.IsFinite(canvasHeight) || canvasHeight <= 0) Add("MAP_CANVAS_HEIGHT_INVALID", nameof(canvasHeight), "The canvas height must be finite and positive.");
        if (!double.IsFinite(X)) Add("MAP_X_INVALID", nameof(X), "The X coordinate must be finite.");
        if (!double.IsFinite(Y)) Add("MAP_Y_INVALID", nameof(Y), "The Y coordinate must be finite.");
        if (!double.IsFinite(Width) || Width <= 0) Add("MAP_WIDTH_INVALID", nameof(Width), "The width must be finite and positive.");
        if (!double.IsFinite(Height) || Height <= 0) Add("MAP_HEIGHT_INVALID", nameof(Height), "The height must be finite and positive.");
        if (double.IsFinite(X) && X < 0) Add("MAP_X_OUTSIDE", nameof(X), "The X coordinate cannot be negative.");
        if (double.IsFinite(Y) && Y < 0) Add("MAP_Y_OUTSIDE", nameof(Y), "The Y coordinate cannot be negative.");

        var right = X + Width;
        var bottom = Y + Height;
        if (!double.IsFinite(right)) Add("MAP_RIGHT_OVERFLOW", nameof(Width), "The right coordinate is invalid.");
        if (!double.IsFinite(bottom)) Add("MAP_BOTTOM_OVERFLOW", nameof(Height), "The bottom coordinate is invalid.");
        if (double.IsFinite(right) && double.IsFinite(canvasWidth) && right > canvasWidth) Add("MAP_RIGHT_OUTSIDE", nameof(Width), "The rectangle exceeds the canvas width.");
        if (double.IsFinite(bottom) && double.IsFinite(canvasHeight) && bottom > canvasHeight) Add("MAP_BOTTOM_OUTSIDE", nameof(Height), "The rectangle exceeds the canvas height.");
        return issues;

        void Add(string code, string field, string message) => issues.Add(new DomainIssue(code, field, message));
    }
}
