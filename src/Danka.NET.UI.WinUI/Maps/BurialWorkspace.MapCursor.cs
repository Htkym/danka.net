using System.Numerics;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private InputPointerSource? cursorSource;
    private InputCursor? previousCursor;
    private InputSystemCursor? resizeCursor;

    private void UpdateMapCursor(CanvasAnimatedControl canvas, Vector2 point)
    {
        var hit = ShapeIndex.Hit(mapCamera, point, InMapLayer, includeLocked: true);
        var marker = mapStructures ? MapGeometry.HitMarker(mapCamera, point, mapHistory.Markers) : null;
        var tip = marker is not null ? marker.LabelRaw ?? Danka.NET.Application.Maps.FacilityMarker.Label(marker.Kind) :
            hit is not null && mapSource is { } source ? MapLabel(source, catalog, hit) : null;
        if (!Equals(Microsoft.UI.Xaml.Controls.ToolTipService.GetToolTip(canvas), tip))
            Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(canvas, tip);
        if (!Busy && MapEditable && mapTool == MapTool.Select && mapSelected.Count == 1 && MapShape is { } shape && IsMapTarget(shape))
        {
            if (EditingVertices && MapGeometry.HitVertex(mapCamera, shape, point) >= 0)
            {
                SetMapCursor(canvas, InputSystemCursorShape.SizeAll);
                return;
            }
            var handle = MapGeometry.HitHandle(mapCamera, shape.Bounds, point, shape.RotationDegrees);
            if (!EditingVertices && handle != MapHandle.Move)
            {
                SetMapCursor(canvas, handle == MapHandle.Rotate ? InputSystemCursorShape.Hand : MapGeometry.CursorAxis(handle, shape.RotationDegrees) switch
                {
                    0 => InputSystemCursorShape.SizeWestEast,
                    1 => InputSystemCursorShape.SizeNorthwestSoutheast,
                    2 => InputSystemCursorShape.SizeNorthSouth,
                    _ => InputSystemCursorShape.SizeNortheastSouthwest
                });
                return;
            }
        }
        ResetMapCursor();
    }

    private void SetMapCursor(CanvasAnimatedControl canvas, InputSystemCursorShape shape)
    {
        if (canvas.XamlRoot?.ContentIsland is not { } island) return;
        if (resizeCursor?.CursorShape == shape && cursorSource?.Cursor == resizeCursor) return;
        ResetMapCursor();
        cursorSource = InputPointerSource.GetForIsland(island);
        previousCursor = cursorSource.Cursor;
        resizeCursor = InputSystemCursor.Create(shape);
        cursorSource.Cursor = resizeCursor;
    }

    private void ResetMapCursor()
    {
        if (cursorSource is null) return;
        if (cursorSource.Cursor == resizeCursor) cursorSource.Cursor = previousCursor;
        resizeCursor?.Dispose();
        resizeCursor = null;
        cursorSource = null;
        previousCursor = null;
    }

    private void MapPointerExited(object sender, PointerRoutedEventArgs args) => ResetMapCursor();
}
