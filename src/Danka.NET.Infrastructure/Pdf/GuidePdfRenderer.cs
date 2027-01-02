using Danka.NET.Application.Maps;
using Danka.NET.Domain.Maps;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Danka.NET.Infrastructure.Pdf;

/// <summary>Renders the fixed, visitor-safe map guide PDF.</summary>
public sealed class GuidePdfRenderer : IGuidePdfRenderer
{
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
            var regular = GuidePdfFontResolver.Font(16);
            var title = GuidePdfFontResolver.Font(22);
            graphics.DrawString("墓所案内", title, XBrushes.Black, new XPoint(36, 42));
            graphics.DrawString("赤い枠が目的の墓所です", regular, XBrushes.Black, new XPoint(36, 72));

            var frame = new XRect(36, 96, page.Width.Point - 72, page.Height.Point - 132);
            graphics.DrawRectangle(new XPen(XColors.DarkGray, 1), frame);
            var destination = snapshot.Shapes.Single(shape => shape.Id == snapshot.SelectedShapeId);
            var area = snapshot.ZoomToSelection
                ? destination.Bounds.VisualBounds(destination.RotationDegrees, destination.Polygon).Surroundings(snapshot.CanvasWidth, snapshot.CanvasHeight)
                : new MapRectangle(0, 0, snapshot.CanvasWidth, snapshot.CanvasHeight);
            if (snapshot.ZoomToSelection) graphics.DrawString("エリア拡大図", regular, XBrushes.Black, new XPoint(690, 72));
            var map = new PdfMap(frame, area);
            graphics.IntersectClip(map.Clip);
            if (snapshot.Background is { } image)
                map.Background(page, graphics, image.Png, image.Scale, image.Offset, cancellationToken);
            var pen = new XPen(XColor.FromArgb(160, XColors.DimGray), 0.75);
            var fill = new XSolidBrush(XColor.FromArgb(24, XColors.Gray));
            foreach (var shape in snapshot.Shapes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (shape.Id != destination.Id) map.Plot(graphics, shape.Bounds, shape.RotationDegrees, shape.Polygon, pen, fill);
            }
            map.Plot(graphics, destination.Bounds, destination.RotationDegrees, destination.Polygon,
                new XPen(XColors.Red, 2), new XSolidBrush(XColor.FromArgb(48, XColors.Red)));
            map.Reserve(map.Rectangle(destination.Bounds.VisualBounds(destination.RotationDegrees, destination.Polygon)));
            var areaFont = GuidePdfFontResolver.Font(10);
            foreach (var shape in snapshot.Shapes)
            {
                if (shape.Id == destination.Id || string.IsNullOrWhiteSpace(shape.AreaLabel)) continue;
                var bounds = map.Rectangle(shape.Bounds.LabelBounds(shape.RotationDegrees, shape.Polygon));
                var size = graphics.MeasureString(shape.AreaLabel, areaFont);
                if (size.Width > bounds.Width || size.Height > bounds.Height) continue;
                var caption = new XRect(bounds.X + (bounds.Width - size.Width) / 2, bounds.Y, size.Width, size.Height);
                graphics.DrawString(shape.AreaLabel, areaFont, XBrushes.Black, caption, XStringFormats.TopCenter);
                map.Reserve(caption);
            }
            map.Facilities(graphics, regular, snapshot.Markers, snapshot.Entrance);
            if (snapshot.ArrowStart is { } start && snapshot.ArrowEnd is { } end)
                DrawArrow(graphics, map.Position(start), map.Position(end));
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var output = new MemoryStream((snapshot.Background?.Png.Length ?? 0) + 65536);
        document.Save(output, false);
        cancellationToken.ThrowIfCancellationRequested();
        return output.ToArray();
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

    private static VisitorGuide SnapshotAndValidate(VisitorGuide guide, CancellationToken cancellationToken)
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
            if (shape is null || shape.Id == Guid.Empty || !identifiers.Add(shape.Id) || !shape.Bounds.Fits(guide.CanvasWidth, guide.CanvasHeight, shape.RotationDegrees, shape.Polygon))
                throw new ArgumentException("The guide shape data is invalid.", nameof(guide));
            if (shape.AreaLabel is { Length: > 256 } || shape.AreaLabel?.Any(char.IsControl) == true)
                throw new ArgumentException("The area label is invalid.", nameof(guide));
            if (shape.Id == guide.SelectedShapeId) selectedCount++;
        }
        if (guide.SelectedShapeId == Guid.Empty || selectedCount != 1) throw new ArgumentException("The selected guide shape is invalid.", nameof(guide));
        if (guide.Entrance is { } entrance && !IsInside(entrance, guide.CanvasWidth, guide.CanvasHeight))
            throw new ArgumentException("The entrance is invalid.", nameof(guide));
        if (guide.ArrowStart.HasValue != guide.ArrowEnd.HasValue ||
            guide.ArrowStart is { } arrowStart && (!IsInside(arrowStart, guide.CanvasWidth, guide.CanvasHeight) || arrowStart == guide.ArrowEnd) ||
            guide.ArrowEnd is { } arrowEnd && !IsInside(arrowEnd, guide.CanvasWidth, guide.CanvasHeight))
            throw new ArgumentException("The guide arrow is invalid.", nameof(guide));
        var markers = guide.Markers?.ToArray() ?? [];
        if (markers.Length > 1000 || markers.Any(marker => marker is null || !Enum.IsDefined(marker.Kind) ||
            !IsInside(marker.Position, guide.CanvasWidth, guide.CanvasHeight)))
            throw new ArgumentException("The facility markers are invalid.", nameof(guide));
        return guide with { Shapes = shapes, Markers = markers };
    }

    private static bool IsInside(MapPoint point, double canvasWidth, double canvasHeight) =>
        IsFinite(point) && point.X >= 0 && point.X <= canvasWidth && point.Y >= 0 && point.Y <= canvasHeight;

    private static bool IsFinite(MapPoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y);
}
