using System.Numerics;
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
        private (ElementTheme Theme, string? Contrast, bool HighContrast)? paletteKey;
        private MapPalette palette;

        public MapPalette Colors(CanvasControl canvas, string? contrast)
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

        public void DrawLabel(CanvasDrawingSession session, CanvasControl canvas, string mark, string? code, Rect rect, Color text)
        {
            if (!labels.TryGetValue((mark, code), out var layout))
            {
                var label = code is null ? mark : $"{mark}  {code}";
                layout = labels[(mark, code)] = new CanvasTextLayout(canvas, label, Text, 1024, 24);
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

        public void Dispose()
        {
            foreach (var layout in labels.Values) layout.Dispose();
            Text.Dispose();
            Dashed.Dispose();
            Dotted.Dispose();
        }
    }

    private MapBrushes? mapBrushes;

    private void DrawMap(CanvasDrawingSession session, CanvasDrawEventArgs args)
    {
        if (mapCanvas is not { } canvas || mapBrushes is not { } brushes || mapSource is null || Runtime.Session.Current is null) return;
        var (surface, text, focus, verified, review, unlinked, highContrast) = brushes.Colors(canvas, ContrastScheme);
        var zoom = mapCamera.Zoom;
        var origin = mapCamera.Pan;
        var end = mapCamera.Screen(mapContent.CanvasWidth, mapContent.CanvasHeight);
        var sheet = new Rect(origin.X, origin.Y, mapContent.CanvasWidth * zoom, mapContent.CanvasHeight * zoom);
        session.Clear(surface);
        using (session.CreateLayer(1f, sheet))
        {
            if (MapLayer is { } layer && mapBitmaps.TryGetValue(layer.AssetId, out var bitmap))
            {
                var offset = mapCamera.Screen(layer.OffsetX, layer.OffsetY);
                var pixels = bitmap.SizeInPixels;
                session.DrawImage(bitmap, new Rect(offset.X, offset.Y, pixels.Width * layer.Scale * zoom, pixels.Height * layer.Scale * zoom));
            }
            if (MapEditable)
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
        var preview = mapDrag is { Tool: MapTool.Select, Shape: not null } drag && MapEditable ? MapPlacementFor(drag) : (MapPlacement?)null;
        var selectedBounds = preview?.Bounds ?? MapShape?.Bounds;
        foreach (var shape in ShapeIndex.InView(mapCamera, mapSize, mapDrag?.Shape?.ShapeId))
        {
            var selected = shape.ShapeId == mapSelection;
            var box = selected && preview.HasValue ? preview.Value.Bounds : shape.Bounds;
            var p = mapCamera.Screen(box.X, box.Y);
            var w = (float)(box.Width * zoom);
            var h = (float)(box.Height * zoom);
            if (p.X + w < 0 || p.Y + h < 0 || p.X > mapSize.X || p.Y > mapSize.Y) continue;
            var rect = new Rect(p.X, p.Y, w, h);
            var confirmed = box == shape.Bounds && MapConfirmed(shape);
            var color = shape.BurialSpaceId is null ? unlinked : confirmed ? verified : review;
            session.FillRectangle(rect, MapAlpha(surface, highContrast ? (byte)255 : (byte)212));
            session.FillRectangle(rect, MapAlpha(selected ? focus : color, selected ? (byte)48 : (byte)16));
            if (confirmed) session.DrawRectangle(rect, color, 2);
            else session.DrawRectangle(rect, color, 2, shape.BurialSpaceId.HasValue ? brushes.Dashed : brushes.Dotted);
            if (w < 16 || h < 16) continue;
            var mark = shape.BurialSpaceId is null ? "◇" : confirmed ? "✓" : "!";
            var code = w >= 52 && h >= 20 ? MapCode(shape.BurialSpaceId) : null;
            brushes.DrawLabel(session, canvas, mark, code, rect, text);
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
        if (selectedBounds is { } selection)
        {
            var p = mapCamera.Screen(selection.X, selection.Y);
            session.DrawRectangle(new Rect(p.X - 3, p.Y - 3, selection.Width * zoom + 6, selection.Height * zoom + 6), focus, 3);
            if (MapEditable)
                foreach (var handle in MapGeometry.Handles)
                {
                    var point = MapGeometry.HandlePoint(mapCamera, selection, handle);
                    var rect = new Rect(point.X - 4, point.Y - 4, 8, 8);
                    session.FillRectangle(rect, surface);
                    session.DrawRectangle(rect, focus, 2);
                }
        }
        if (mapTab == 3) DrawMapGuide(session, brushes, focus, surface);
    }

    private void DrawMapGuide(CanvasDrawingSession session, MapBrushes brushes, Color focus, Color surface)
    {
        var guide = mapGuide;
        if (mapDrag is { } drag)
        {
            if (drag.Tool == MapTool.Arrow) guide = guide with { Start = MapGuidePoint(drag, drag.Start), End = MapGuidePoint(drag, drag.Point) };
            if (drag.Tool == MapTool.Entrance) guide = guide with { Entrance = MapGuidePoint(drag, drag.Point) };
        }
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
