using Danka.NET.Domain.Common;

namespace Danka.NET.Domain.Maps;

public readonly record struct MapViewport(double Zoom, MapPoint Pan)
{
    public MapPoint ToScreen(MapPoint local)
    {
        Validate();
        if (!IsFinite(local)) throw DomainValidation.Exception("MAP_POINT_INVALID", nameof(local), "The local point must be finite.");
        return Checked(local.X * Zoom + Pan.X, local.Y * Zoom + Pan.Y);
    }

    public MapPoint ToLocal(MapPoint screen)
    {
        Validate();
        if (!IsFinite(screen)) throw DomainValidation.Exception("MAP_POINT_INVALID", nameof(screen), "The screen point must be finite.");
        return Checked((screen.X - Pan.X) / Zoom, (screen.Y - Pan.Y) / Zoom);
    }

    private void Validate()
    {
        if (!double.IsFinite(Zoom) || Zoom <= 0 || !IsFinite(Pan))
            throw DomainValidation.Exception("MAP_VIEWPORT_INVALID", nameof(Zoom), "The viewport must have a finite positive zoom and pan.");
    }

    private static MapPoint Checked(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
            throw DomainValidation.Exception("MAP_TRANSFORM_OVERFLOW", "point", "The map coordinate transform overflowed.");
        return new(x, y);
    }

    private static bool IsFinite(MapPoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y);
}
