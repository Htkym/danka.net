using System.Buffers.Binary;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Maps;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Danka.NET.Infrastructure.Pdf;

/// <summary>Renders the fixed, visitor-safe map guide PDF.</summary>
public sealed class GuidePdfRenderer : IGuidePdfRenderer
{
    private const int MaxPngLength = 64 * 1024 * 1024;
    private const long MaxPngPixels = 16L * 1024 * 1024;
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public byte[] Render(VisitorGuide guide, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(guide);
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = SnapshotAndValidate(guide, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        GuidePdfFontResolver.EnsureInstalled();

        using var document = new PdfDocument();
        document.Info.Title = "墓所案内";
        document.Info.Creator = "Danka.NET";
        document.Info.Author = string.Empty;
        document.Info.Subject = string.Empty;
        document.Info.Keywords = string.Empty;
        var page = document.AddPage();
        page.Size = PageSize.A4;
        page.Orientation = PageOrientation.Landscape;

        using (var graphics = XGraphics.FromPdfPage(page))
        {
            var regular = new XFont(GuidePdfFontResolver.FamilyName, 16, XFontStyleEx.Regular, new XPdfFontOptions(PdfFontEmbedding.EmbedCompleteFontFile));
            var title = new XFont(GuidePdfFontResolver.FamilyName, 22, XFontStyleEx.Regular, new XPdfFontOptions(PdfFontEmbedding.EmbedCompleteFontFile));
            graphics.DrawString("墓所案内", title, XBrushes.Black, new XPoint(36, 42));
            graphics.DrawString("赤い枠が目的の墓所です", regular, XBrushes.Black, new XPoint(36, 72));

            var frame = new XRect(36, 96, page.Width.Point - 72, page.Height.Point - 132);
            graphics.DrawRectangle(new XPen(XColors.DarkGray, 1), frame);
            var scale = Math.Min(frame.Width / snapshot.CanvasWidth, frame.Height / snapshot.CanvasHeight);
            if (!double.IsFinite(scale) || scale <= 0) throw new ArgumentException("The guide scale is invalid.", nameof(guide));
            var map = new XRect(
                frame.X + (frame.Width - snapshot.CanvasWidth * scale) / 2,
                frame.Y + (frame.Height - snapshot.CanvasHeight * scale) / 2,
                snapshot.CanvasWidth * scale,
                snapshot.CanvasHeight * scale);
            if (!IsUsableRectangle(map)) throw new ArgumentException("The guide layout is invalid.", nameof(guide));

            cancellationToken.ThrowIfCancellationRequested();
            DrawBackground(graphics, snapshot.Background, frame, map, scale);
            foreach (var shape in snapshot.Shapes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bounds = shape.Bounds;
                var rectangle = new XRect(map.X + bounds.X * scale, map.Y + bounds.Y * scale, bounds.Width * scale, bounds.Height * scale);
                if (!IsUsableRectangle(rectangle)) throw new ArgumentException("The guide layout is invalid.", nameof(guide));
                var selected = shape.Id == snapshot.SelectedShapeId;
                graphics.DrawRectangle(selected ? new XPen(XColors.Red, 2) : new XPen(XColor.FromArgb(160, XColors.DimGray), 0.75),
                    selected ? new XSolidBrush(XColor.FromArgb(48, XColors.Red)) : new XSolidBrush(XColor.FromArgb(24, XColors.Gray)), rectangle);
            }

            if (snapshot.Entrance is { } entrance)
            {
                var point = ToPage(entrance, map, scale);
                if (!IsFinite(point)) throw new ArgumentException("The entrance is invalid.", nameof(guide));
                graphics.DrawEllipse(XBrushes.DarkBlue, point.X - 3, point.Y - 3, 6, 6);
                DrawEntranceLabel(graphics, regular, point, map);
            }
            if (snapshot.ArrowStart is { } start && snapshot.ArrowEnd is { } end)
                DrawArrow(graphics, ToPage(start, map, scale), ToPage(end, map, scale));
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var output = new MemoryStream();
        document.Save(output, false);
        cancellationToken.ThrowIfCancellationRequested();
        return output.ToArray();
    }

    private static void DrawBackground(XGraphics graphics, BackgroundSnapshot? background, XRect frame, XRect map, double canvasScale)
    {
        if (background is null) return;
        try
        {
            using var stream = new MemoryStream(background.Png, 0, background.Png.Length, writable: false, publiclyVisible: true);
            using var image = XImage.FromStream(stream);
            var state = graphics.Save();
            try
            {
                graphics.IntersectClip(map);
                var x = map.X + background.Offset.X * canvasScale;
                var y = map.Y + background.Offset.Y * canvasScale;
                var width = image.PixelWidth * background.Scale * canvasScale;
                var height = image.PixelHeight * background.Scale * canvasScale;
                if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
                    throw new InvalidDataException("The guide background is invalid.");
                graphics.DrawImage(image, x, y, width, height);
            }
            finally { graphics.Restore(state); }
        }
        catch (ArgumentException)
        {
            throw new InvalidDataException("The guide background is invalid.");
        }
        catch (InvalidOperationException)
        {
            throw new InvalidDataException("The guide background is invalid.");
        }
    }

    private static void DrawArrow(XGraphics graphics, XPoint start, XPoint end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (!double.IsFinite(dx) || !double.IsFinite(dy) || !double.IsFinite(length) || length <= 0)
            throw new ArgumentException("The guide arrow is invalid.");
        var unitX = dx / length;
        var unitY = dy / length;
        var pen = new XPen(XColors.DarkBlue, 1.5);
        graphics.DrawLine(pen, start, end);
        graphics.DrawLine(pen, end, new XPoint(end.X - 10 * unitX + 5 * unitY, end.Y - 10 * unitY - 5 * unitX));
        graphics.DrawLine(pen, end, new XPoint(end.X - 10 * unitX - 5 * unitY, end.Y - 10 * unitY + 5 * unitX));
    }

    private static XPoint ToPage(MapPoint point, XRect map, double scale) => new(map.X + point.X * scale, map.Y + point.Y * scale);

    private static void DrawEntranceLabel(XGraphics graphics, XFont font, XPoint point, XRect map)
    {
        var size = graphics.MeasureString("入口", font);
        if (!double.IsFinite(size.Width) || !double.IsFinite(size.Height) || size.Width > map.Width || size.Height > map.Height)
            throw new ArgumentException("The entrance label cannot fit the guide map.");
        var x = Math.Clamp(point.X + 6, map.X, map.X + map.Width - size.Width);
        var y = Math.Clamp(point.Y - size.Height / 2, map.Y, map.Y + map.Height - size.Height);
        graphics.DrawString("入口", font, XBrushes.DarkBlue, new XPoint(x, y));
    }

    private static GuideSnapshot SnapshotAndValidate(VisitorGuide guide, CancellationToken cancellationToken)
    {
        if (!double.IsFinite(guide.CanvasWidth) || guide.CanvasWidth <= 0 || !double.IsFinite(guide.CanvasHeight) || guide.CanvasHeight <= 0)
            throw new ArgumentException("The guide canvas is invalid.", nameof(guide));
        if (guide.Shapes is null || guide.Shapes.Count == 0) throw new ArgumentException("The guide requires shapes.", nameof(guide));
        var shapes = guide.Shapes.ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        var identifiers = new HashSet<Guid>();
        var selectedCount = 0;
        foreach (var shape in shapes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (shape is null || shape.Id == Guid.Empty || !identifiers.Add(shape.Id) || !IsValidRectangle(shape.Bounds, guide.CanvasWidth, guide.CanvasHeight))
                throw new ArgumentException("The guide shape data is invalid.", nameof(guide));
            if (shape.Id == guide.SelectedShapeId) selectedCount++;
        }
        if (guide.SelectedShapeId == Guid.Empty || selectedCount != 1) throw new ArgumentException("The selected guide shape is invalid.", nameof(guide));
        if (guide.Entrance is { } entrance && !IsInside(entrance, guide.CanvasWidth, guide.CanvasHeight))
            throw new ArgumentException("The entrance is invalid.", nameof(guide));
        if (guide.ArrowStart.HasValue != guide.ArrowEnd.HasValue ||
            guide.ArrowStart is { } arrowStart && (!IsInside(arrowStart, guide.CanvasWidth, guide.CanvasHeight) || arrowStart == guide.ArrowEnd) ||
            guide.ArrowEnd is { } arrowEnd && !IsInside(arrowEnd, guide.CanvasWidth, guide.CanvasHeight))
            throw new ArgumentException("The guide arrow is invalid.", nameof(guide));
        return new GuideSnapshot(guide.CanvasWidth, guide.CanvasHeight, shapes, guide.SelectedShapeId, SnapshotBackground(guide.Background, cancellationToken), guide.Entrance, guide.ArrowStart, guide.ArrowEnd);
    }

    private static BackgroundSnapshot? SnapshotBackground(VisitorGuideBackground? background, CancellationToken cancellationToken)
    {
        if (background is null) return null;
        if (background.Png is null || background.Png.Length > MaxPngLength || !double.IsFinite(background.Scale) || background.Scale <= 0 || !IsFinite(background.Offset))
            throw new InvalidDataException("The guide background is invalid.");
        var png = background.Png.ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(PngSignature) || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8) || BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(8, 4)) != 13)
            throw new InvalidDataException("The guide background is invalid.");
        var width = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4));
        var height = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4));
        if (width == 0 || height == 0 || (ulong)width * height > MaxPngPixels)
            throw new InvalidDataException("The guide background is invalid.");
        return new BackgroundSnapshot(png, background.Scale, background.Offset);
    }

    private static bool IsValidRectangle(MapRectangle bounds, double canvasWidth, double canvasHeight) =>
        double.IsFinite(bounds.X) && double.IsFinite(bounds.Y) && double.IsFinite(bounds.Width) && double.IsFinite(bounds.Height) &&
        bounds.X >= 0 && bounds.Y >= 0 && bounds.Width > 0 && bounds.Height > 0 &&
        double.IsFinite(bounds.X + bounds.Width) && double.IsFinite(bounds.Y + bounds.Height) &&
        bounds.X + bounds.Width <= canvasWidth && bounds.Y + bounds.Height <= canvasHeight;

    private static bool IsInside(MapPoint point, double canvasWidth, double canvasHeight) =>
        IsFinite(point) && point.X >= 0 && point.X <= canvasWidth && point.Y >= 0 && point.Y <= canvasHeight;

    private static bool IsFinite(MapPoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y);

    private static bool IsFinite(XPoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y);

    private static bool IsUsableRectangle(XRect rectangle) =>
        double.IsFinite(rectangle.X) && double.IsFinite(rectangle.Y) && double.IsFinite(rectangle.Width) && double.IsFinite(rectangle.Height) &&
        rectangle.Width > 0 && rectangle.Height > 0 && double.IsFinite(rectangle.X + rectangle.Width) && double.IsFinite(rectangle.Y + rectangle.Height);

    private sealed record GuideSnapshot(double CanvasWidth, double CanvasHeight, VisitorGuideShape[] Shapes, Guid SelectedShapeId, BackgroundSnapshot? Background, MapPoint? Entrance, MapPoint? ArrowStart, MapPoint? ArrowEnd);
    private sealed record BackgroundSnapshot(byte[] Png, double Scale, MapPoint Offset);
}
