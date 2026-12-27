using System.Numerics;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Maps;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private readonly record struct MapPalette(Color Surface, Color Text, Color Focus, Color Verified, Color Review, Color Unlinked, bool HighContrast);

    private sealed class MapBrushes : IDisposable
    {
        public readonly CanvasStrokeStyle Dashed = new() { DashStyle = CanvasDashStyle.Dash };
        public readonly CanvasStrokeStyle Dotted = new() { DashStyle = CanvasDashStyle.Dot };
        public readonly CanvasTextFormat Text = new()
        {
            FontFamily = "Yu Gothic UI", FontSize = 14, WordWrapping = CanvasWordWrapping.NoWrap,
            HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center,
            Options = CanvasDrawTextOptions.Clip
        };
        private readonly AccessibilitySettings accessibility = new();
        private readonly UISettings settings = new();
        private readonly Dictionary<(string Mark, string? Code), CanvasTextLayout> labels = [];
        private readonly Dictionary<Guid, CanvasGeometry> contours = [];
        private MapShapeIndex? contourIndex;
        private (ElementTheme Theme, string? Contrast, bool HighContrast)? paletteKey;
        private MapPalette palette;

        public MapPalette Colors(FrameworkElement canvas, string? contrast)
        {
            var key = (canvas.ActualTheme, contrast, accessibility.HighContrast);
            if (key == paletteKey) return palette;
            Color Resolve(ThemeRef theme, UIElementType fallback) =>
                !key.HighContrast && ThemeRef.Resolve(theme.ResourceKey, key.ActualTheme == ElementTheme.Dark) is SolidColorBrush brush
                    ? brush.Color : settings.UIElementColor(fallback);
            palette = new(Resolve(Theme.SolidBackground, UIElementType.Window), Resolve(Theme.PrimaryText, UIElementType.WindowText),
                Resolve(Theme.AccentText, UIElementType.Highlight), Resolve(Theme.SystemSuccess, UIElementType.WindowText),
                Resolve(Theme.SystemCaution, UIElementType.WindowText), Resolve(Theme.SecondaryText, UIElementType.WindowText), key.HighContrast);
            paletteKey = key;
            return palette;
        }

        public void DrawLabel(CanvasDrawingSession session, string mark, string? code, Rect rect, Color text)
        {
            if (!labels.TryGetValue((mark, code), out var layout))
            {
                var label = code is null ? mark : $"{mark}  {code}";
                layout = labels[(mark, code)] = new CanvasTextLayout(session, label, Text, 1024, 24);
            }
            var x = (float)(rect.X + rect.Width / 2) - 512;
            var y = (float)(rect.Y + rect.Height / 2) - 12;
            if (code is not null && layout.LayoutBounds.Width > rect.Width)
            {
                using var clip = session.CreateLayer(1, rect);
                session.DrawTextLayout(layout, x, y, text);
            }
            else session.DrawTextLayout(layout, x, y, text);
        }

        public CanvasGeometry Contour(CanvasDrawingSession session, MapShapeIndex index, MapShapeDraft shape)
        {
            if (index != contourIndex)
            {
                foreach (var old in contours.Values) old.Dispose();
                contours.Clear();
                contourIndex = index;
            }
            if (!contours.TryGetValue(shape.ShapeId, out var contour))
            {
                var points = shape.Bounds.Outline(shape.RotationDegrees, shape.Polygon);
                contour = CanvasGeometry.CreatePolygon(session, points.Select(point => new Vector2((float)point.X, (float)point.Y)).ToArray());
                contours.Add(shape.ShapeId, contour);
            }
            return contour;
        }

        public void Dispose()
        {
            foreach (var layout in labels.Values) layout.Dispose();
            foreach (var contour in contours.Values) contour.Dispose();
            Text.Dispose();
            Dashed.Dispose();
            Dotted.Dispose();
        }
    }

    private sealed record MapFrame(
        MapCamera Camera, Vector2 Size, MapSnapshot Source, Catalog Catalog, MapDraftInput Content,
        MapShapeIndex Shapes, MapShapeDraft? Selected, MapPlacement? Preview, bool Editable, MapGuide? Guide,
        IReadOnlySet<Guid> Selection, MapDrag? Drag, bool EditingVertices, int Vertex, Guid? MarkerId,
        MapBackgroundInput? Layer, CanvasBitmap? Bitmap, MapBrushes Brushes, MapPalette Colors, CancellationToken Session);

    private readonly Lock mapDrawGate = new();
    private MapBrushes? mapBrushes;
    private volatile MapFrame? mapFrame;

    private void InvalidateMap()
    {
        if (mapCanvas is not { } canvas || mapBrushes is not { } brushes || mapSource is null || SessionToken.IsCancellationRequested) return;
        var editable = MapEditable;
        var preview = mapDrag is { Tool: MapTool.Select, Shape: not null } drag && editable ? MapPlacementFor(drag) : (MapPlacement?)null;
        var bitmap = MapLayer is { } layer ? mapBitmaps.GetValueOrDefault(layer.AssetId) : null;
        mapFrame = new(mapCamera, mapSize, mapSource, catalog, CurrentMap, ShapeIndex, MapShape, preview, editable,
            mapTab == 3 ? PreviewGuide() : null, mapSelected, mapDrag, EditingVertices, mapVertex, mapMarkerId,
            MapLayer, bitmap, brushes, brushes.Colors(canvas, ContrastScheme), SessionToken);
        canvas.Invalidate();
    }

    private void DrawMap(CanvasDrawingSession session, CanvasAnimatedDrawEventArgs args, object? state)
    {
        lock (mapDrawGate)
        {
            if (mapFrame is { Session.IsCancellationRequested: false } frame) DrawMapFrame(session, frame);
        }
    }

    private static void DrawMapFrame(CanvasDrawingSession session, MapFrame frame)
    {
        var mapCamera = frame.Camera;
        var mapSize = frame.Size;
        var mapContent = frame.Content;
        var brushes = frame.Brushes;
        var (surface, text, focus, verified, review, unlinked, highContrast) = frame.Colors;
        var zoom = mapCamera.Zoom;
        var origin = mapCamera.Pan;
        var end = mapCamera.Screen(mapContent.CanvasWidth, mapContent.CanvasHeight);
        var sheet = new Rect(origin.X, origin.Y, mapContent.CanvasWidth * zoom, mapContent.CanvasHeight * zoom);
        session.Clear(surface);
        using (session.CreateLayer(1f, sheet))
        {
            if (frame.Layer is { } layer && frame.Bitmap is { } bitmap)
            {
                var offset = mapCamera.Screen(layer.OffsetX, layer.OffsetY);
                var pixels = bitmap.SizeInPixels;
                session.DrawImage(bitmap, new Rect(offset.X, offset.Y, pixels.Width * layer.Scale * zoom, pixels.Height * layer.Scale * zoom));
            }
            if (frame.Editable)
            {
                var step = mapCamera.GridStep * zoom;
                var line = MapAlpha(text, highContrast ? (byte)72 : (byte)24);
                for (var x = origin.X % step; x < mapSize.X; x += step)
                    session.DrawLine(x, 0, x, mapSize.Y, line);
                for (var y = origin.Y % step; y < mapSize.Y; y += step)
                    session.DrawLine(0, y, mapSize.X, y, line);
            }
        }
        session.DrawRectangle(sheet, MapAlpha(text, 112));
        var preview = frame.Preview;
        var selectedBounds = preview?.Bounds ?? frame.Selected?.Bounds;
        foreach (var shape in frame.Shapes.InView(mapCamera, mapSize, preview.HasValue ? frame.Selected?.ShapeId : null))
        {
            var selected = frame.Selection.Count == 1 ? shape.ShapeId == frame.Selected?.ShapeId : frame.Selection.Contains(shape.ShapeId);
            var box = shape.Bounds;
            if (selected && preview is { } moving && frame.Selected is { } active)
                box = active == shape ? moving.Bounds : box with
                {
                    X = box.X + moving.Bounds.X - active.Bounds.X,
                    Y = box.Y + moving.Bounds.Y - active.Bounds.Y
                };
            var simple = shape.RotationDegrees == 0 && shape.Polygon is null;
            var visible = simple ? box : frame.Shapes.VisibleBounds(shape, box);
            var p = mapCamera.Screen(visible.X, visible.Y);
            var w = (float)(visible.Width * zoom);
            var h = (float)(visible.Height * zoom);
            if (p.X + w < 0 || p.Y + h < 0 || p.X > mapSize.X || p.Y > mapSize.Y) continue;
            var rect = new Rect(p.X, p.Y, w, h);
            var confirmed = box == shape.Bounds && MapConfirmed(frame.Source, mapContent, shape);
            var color = shape.BurialSpaceId is null ? unlinked : confirmed ? verified : review;
            var background = MapAlpha(surface, highContrast ? (byte)255 : (byte)212);
            var fill = MapAlpha(selected ? focus : color, selected ? (byte)48 : (byte)16);
            var stroke = selected ? focus : color;
            var style = shape.BurialSpaceId.HasValue ? brushes.Dashed : brushes.Dotted;
            if (simple)
            {
                session.FillRectangle(rect, background);
                session.FillRectangle(rect, fill);
                if (confirmed) session.DrawRectangle(rect, stroke, 2);
                else session.DrawRectangle(rect, stroke, 2, style);
            }
            else
            {
                DrawContour(session, frame, shape, box, background, fill, stroke, confirmed ? null : style, selected);
                if (shape.Polygon is not null)
                {
                    var label = frame.Shapes.VisibleBounds(shape, box, label: true);
                    p = mapCamera.Screen(label.X, label.Y);
                    w = (float)(label.Width * zoom);
                    h = (float)(label.Height * zoom);
                    rect = new Rect(p.X, p.Y, w, h);
                }
            }
            if (w < 16 || h < 16) continue;
            var mark = shape.BurialSpaceId is null ? "◇" : confirmed ? "✓" : "!";
            var code = w >= 52 && h >= 20 ? MapCode(frame.Source, frame.Catalog, shape.BurialSpaceId) : null;
            brushes.DrawLabel(session, mark, code, rect, text);
        }
        if (preview?.GuideX is { } gx)
        {
            var x = mapCamera.Screen(gx, 0).X;
            session.DrawLine(x, origin.Y, x, end.Y, focus, 1, brushes.Dashed);
        }
        if (preview?.GuideY is { } gy)
        {
            var y = mapCamera.Screen(0, gy).Y;
            session.DrawLine(origin.X, y, end.X, y, focus, 1, brushes.Dashed);
        }
        if (selectedBounds is { } selection && frame.Selected is { } chosen && frame.Selection.Count == 1)
        {
            var p = mapCamera.Screen(selection.X, selection.Y);
            if (chosen.RotationDegrees == 0 && chosen.Polygon is null)
                session.DrawRectangle(new Rect(p.X - 3, p.Y - 3, selection.Width * zoom + 6, selection.Height * zoom + 6), focus, 3);
            if (frame.EditingVertices)
            {
                var points = VertexPoints(frame, chosen, selection);
                for (var i = 0; i < points.Length; i++)
                {
                    var point = mapCamera.Screen(points[i].X, points[i].Y);
                    session.FillCircle(point, 5, i == frame.Vertex ? focus : surface);
                    session.DrawCircle(point, 5, focus, 2);
                }
            }
            else if (frame.Editable)
                foreach (var handle in MapGeometry.Handles)
                {
                    var point = MapGeometry.HandlePoint(mapCamera, selection, handle, chosen.RotationDegrees);
                    var rect = new Rect(point.X - 4, point.Y - 4, 8, 8);
                    session.FillRectangle(rect, surface);
                    session.DrawRectangle(rect, focus, 2);
                }
        }
        if (mapContent.Markers is { } markers)
            foreach (var marker in markers)
            {
                if (marker.Kind == FacilityKind.Entrance && frame.Guide?.Entrance is not null) continue;
                var point = mapCamera.Screen(marker.Position.X, marker.Position.Y);
                var label = new Rect(point.X - 34, point.Y + 11, 68, 22);
                session.FillCircle(point, 7, marker.Id == frame.MarkerId ? focus : surface);
                session.DrawCircle(point, 7, focus, 3);
                session.FillRectangle(label, surface);
                brushes.DrawLabel(session, FacilityMarker.Label(marker.Kind), null, label, focus);
            }
        if (frame.Drag is { Tool: MapTool.Range } range)
        {
            var p = Vector2.Min(range.Start, range.Point);
            var size = Vector2.Abs(range.Point - range.Start);
            var rect = new Rect(p.X, p.Y, size.X, size.Y);
            session.FillRectangle(rect, MapAlpha(focus, 32));
            session.DrawRectangle(rect, focus, 1.5f, brushes.Dashed);
        }
        if (frame.Guide is { } guide) DrawMapGuide(session, brushes, focus, surface, mapCamera, guide);
    }

    private static MapPoint[] VertexPoints(MapFrame frame, MapShapeDraft shape, MapRectangle box)
    {
        var points = box.Outline(shape.RotationDegrees, shape.Polygon);
        if (frame.Drag is { Tool: MapTool.Vertex } drag && drag.Shape == shape && drag.Vertex >= 0 && drag.Vertex < points.Length)
        {
            var vertex = MapGeometry.Vertex(drag.Camera, shape, drag.Point);
            points[drag.Vertex] = box.Rotate(new(box.X + vertex.X * box.Width, box.Y + vertex.Y * box.Height), shape.RotationDegrees);
        }
        return points;
    }

    private static void DrawContour(CanvasDrawingSession session, MapFrame frame, MapShapeDraft shape, MapRectangle box,
        Color background, Color fill, Color stroke, CanvasStrokeStyle? style, bool selected)
    {
        var resize = box.Width != shape.Bounds.Width || box.Height != shape.Bounds.Height || selected && frame.Drag?.Tool == MapTool.Vertex;
        using var transient = resize ? CanvasGeometry.CreatePolygon(session, VertexPoints(frame, shape, box)
            .Select(point => new Vector2((float)point.X, (float)point.Y)).ToArray()) : null;
        var contour = transient ?? frame.Brushes.Contour(session, frame.Shapes, shape);
        var transform = session.Transform;
        try
        {
            session.Transform = resize ? frame.Camera.Transform :
                Matrix3x2.CreateTranslation((float)(box.X - shape.Bounds.X), (float)(box.Y - shape.Bounds.Y)) * frame.Camera.Transform;
            session.FillGeometry(contour, background);
            session.FillGeometry(contour, fill);
            var width = (selected ? 3 : 2) / frame.Camera.Zoom;
            if (style is null) session.DrawGeometry(contour, stroke, width);
            else session.DrawGeometry(contour, stroke, width, style);
        }
        finally { session.Transform = transform; }
    }

    private MapGuide PreviewGuide()
    {
        var guide = mapGuide;
        if (mapDrag is { } drag)
        {
            if (drag.Tool == MapTool.Arrow) guide = guide with { Start = MapGuidePoint(drag, drag.Start), End = MapGuidePoint(drag, drag.Point) };
            if (drag.Tool == MapTool.Entrance) guide = guide with { Entrance = MapGuidePoint(drag, drag.Point) };
        }
        return guide;
    }

    private static void DrawMapGuide(CanvasDrawingSession session, MapBrushes brushes, Color focus, Color surface,
        MapCamera mapCamera, MapGuide guide)
    {
        if (guide.Entrance is { } entrance)
        {
            var p = mapCamera.Screen(entrance.X, entrance.Y);
            session.FillCircle(p, 8, surface);
            session.DrawCircle(p, 8, focus, 3);
            var label = new Rect(p.X - 20, p.Y + 12, 40, 24);
            session.FillRectangle(label, surface);
            session.DrawText("入口", label, focus, brushes.Text);
        }
        if (guide.Start is not { } from || guide.End is not { } to) return;
        var a = mapCamera.Screen(from.X, from.Y);
        var b = mapCamera.Screen(to.X, to.Y);
        if (Vector2.DistanceSquared(a, b) < 1) return;
        var direction = Vector2.Normalize(b - a);
        var perpendicular = new Vector2(-direction.Y, direction.X);
        session.DrawLine(a, b, surface, 7);
        session.DrawLine(a, b, focus, 4);
        session.DrawLine(b, b - direction * 14 + perpendicular * 8, focus, 4);
        session.DrawLine(b, b - direction * 14 - perpendicular * 8, focus, 4);
    }

    private static Color MapAlpha(Color color, byte alpha) => new() { A = alpha, R = color.R, G = color.G, B = color.B };
}
