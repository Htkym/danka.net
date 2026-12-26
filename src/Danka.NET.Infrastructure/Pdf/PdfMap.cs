using System.Buffers.Binary;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Maps;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Danka.NET.Infrastructure.Pdf;

internal sealed class PdfMap
{
    private const int MaxPngLength = 64 * 1024 * 1024;
    private const long MaxPngPixels = 16L * 1024 * 1024;
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private readonly double scale;
    private readonly MapRectangle area;
    public XRect Clip { get; }

    internal PdfMap(XRect frame, MapRectangle area)
    {
        this.area = area;
        scale = Math.Min(frame.Width / area.Width, frame.Height / area.Height);
        if (!double.IsFinite(scale) || scale <= 0) throw new ArgumentException("The map scale is invalid.");
        Clip = new(frame.X + (frame.Width - area.Width * scale) / 2, frame.Y + (frame.Height - area.Height * scale) / 2,
            area.Width * scale, area.Height * scale);
        if (!Usable(Clip)) throw new ArgumentException("The map layout is invalid.");
    }

    public XPoint Position(MapPoint point) => new(Clip.X + (point.X - area.X) * scale, Clip.Y + (point.Y - area.Y) * scale);

    public XRect Rectangle(MapRectangle bounds)
    {
        var origin = Position(new(bounds.X, bounds.Y));
        var rectangle = new XRect(origin.X, origin.Y, bounds.Width * scale, bounds.Height * scale);
        if (!Usable(rectangle)) throw new ArgumentException("The map geometry is invalid.");
        return rectangle;
    }

    public void Plot(XGraphics graphics, MapRectangle bounds, double rotation, MapPolygon? polygon, XPen pen, XBrush fill)
    {
        if (rotation == 0 && polygon is null) graphics.DrawRectangle(pen, fill, Rectangle(bounds));
        else graphics.DrawPolygon(pen, fill, bounds.Outline(rotation, polygon).Select(Position).ToArray(), XFillMode.Winding);
    }

    public void Facilities(XGraphics graphics, XFont font, IReadOnlyList<FacilityMarker>? markers, MapPoint? entrance = null)
    {
        if (markers is not null)
            foreach (var marker in markers)
                if (marker.Kind != FacilityKind.Entrance || entrance is null) Draw(marker.Kind, marker.Position);
        if (entrance is { } point) Draw(FacilityKind.Entrance, point);

        void Draw(FacilityKind kind, MapPoint position)
        {
            if (!area.Contains(position)) return;
            var label = FacilityMarker.Label(kind);
            var size = graphics.MeasureString(label, font);
            if (!double.IsFinite(size.Width) || !double.IsFinite(size.Height) || size.Width > Clip.Width || size.Height > Clip.Height)
                throw new ArgumentException("The facility label cannot fit the map.");
            var point = Position(position);
            var x = point.X + 6 + size.Width > Clip.Right ? point.X - size.Width - 6 : point.X + 6;
            var y = Math.Clamp(point.Y - size.Height / 2, Clip.Y, Clip.Bottom - size.Height);
            var box = new XRect(Math.Clamp(x, Clip.X, Clip.Right - size.Width), y, size.Width, size.Height);
            graphics.DrawEllipse(XBrushes.DarkBlue, point.X - 3, point.Y - 3, 6, 6);
            graphics.DrawRectangle(XBrushes.White, box);
            graphics.DrawString(label, font, XBrushes.DarkBlue, box, XStringFormats.TopLeft);
        }
    }

    public void Background(PdfPage page, XGraphics graphics, byte[] source, double imageScale, MapPoint offset, CancellationToken token)
    {
        if (source is null || source.Length > MaxPngLength || !double.IsFinite(imageScale) || imageScale <= 0 ||
            !double.IsFinite(offset.X) || !double.IsFinite(offset.Y)) throw Invalid();
        var png = source.ToArray();
        try
        {
            token.ThrowIfCancellationRequested();
            if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(PngSignature) || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8) ||
                BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(8, 4)) != 13) throw Invalid();
            var width = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4));
            var height = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4));
            if (width == 0 || height == 0 || (ulong)width * height > MaxPngPixels) throw Invalid();
            var origin = Position(offset);
            var bounds = new XRect(origin.X, origin.Y, width * imageScale * scale, height * imageScale * scale);
            if (!Usable(bounds)) throw Invalid();
            if (MapPng.TryDraw(page, png, (int)width, (int)height, bounds, Clip, token)) return;
            using var stream = new MemoryStream(png, 0, png.Length, writable: false, publiclyVisible: true);
            using var image = XImage.FromStream(stream);
            graphics.DrawImage(image, bounds);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or EndOfStreamException)
        {
            throw Invalid();
        }
        finally { Array.Clear(png); }
    }

    private static InvalidDataException Invalid() => new("The map background is invalid.");

    private static bool Usable(XRect rectangle) =>
        double.IsFinite(rectangle.X) && double.IsFinite(rectangle.Y) && double.IsFinite(rectangle.Width) && double.IsFinite(rectangle.Height) &&
        rectangle.Width > 0 && rectangle.Height > 0 && double.IsFinite(rectangle.Right) && double.IsFinite(rectangle.Bottom) &&
        rectangle.Right > rectangle.X && rectangle.Bottom > rectangle.Y;
}
