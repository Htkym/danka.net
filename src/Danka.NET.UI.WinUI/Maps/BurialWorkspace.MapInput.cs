using System.Numerics;
using Danka.NET.Domain.Common;
using Danka.NET.Domain.Maps;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Input;
using Microsoft.UI.Reactor.Advanced.Win2D;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;
using static Microsoft.UI.Reactor.Advanced.Factories;
using static Microsoft.UI.Reactor.GridSize;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private enum MapTool { Select, Entrance, Arrow, Pan, Range, Facility, Vertex, Marker, Draw, Polygon, Grid }

    private sealed record MapDrag(uint PointerId, MapTool Tool, Vector2 Start, Vector2 Point,
        MapCamera Camera, MapShapeDraft? Shape, MapHandle Handle, int Vertex);

    private MapCamera mapCamera = new(1, Vector2.Zero);
    private Vector2 mapSize;
    private bool mapFit = true;
    private MapRectangle? mapFocus;
    private MapTool mapTool;
    private MapDrag? mapDrag;
    private Microsoft.UI.Xaml.Controls.TextBlock? zoomReadout;

    private Element MapSurface()
    {
        var animation = Win2DAnimatedCanvas(static (_, _) => { }, DrawMap) with { OnCreateResources = CreateMapResourcesAsync };
        var canvas = animation.TargetFps(60)
            .WithKey($"map-{mapSource?.Document.Id:N}-{mapContent.InternalBackground?.AssetId:N}-{mapContent.VisitorBackground?.AssetId:N}")
            .Set(control =>
            {
                _ = LoadMapLayerAsync(control);
                InvalidateMap();
            })
            .AutomationId("BurialMapWin2DCanvas")
            .AutomationName("図面。" + MapKeys)
            .IsTabStop()
            .OnMount(control => MountMap((CanvasAnimatedControl)control))
            .OnUnmount(control => { if (control == mapCanvas) UnmountMap(); })
            .OnSizeChanged((_, args) =>
            {
                var next = new Vector2((float)args.NewSize.Width, (float)args.NewSize.Height);
                if (next.X <= 0 || next.Y <= 0 || next == mapSize) return;
                var shift = (next - mapSize) / 2;
                mapSize = next;
                if (mapFocus is { } box) FocusMapShape(box);
                else if (mapFit) FitMap();
                else mapCamera = mapCamera with { Pan = mapCamera.Pan + shift };
                InvalidateCamera();
            })
            .OnPointerPressed(MapPressed)
            .OnPointerMoved(MapMoved)
            .OnPointerReleased(MapReleased)
            .OnPointerCaptureLost(MapCancelled)
            .OnPointerCanceled(MapCancelled)
            .OnPointerWheelChanged((sender, args) =>
            {
                if (mapDrag is not null || Busy) return;
                var point = args.GetCurrentPoint((UIElement)sender);
                ZoomMap(MapPosition(point), point.Properties.MouseWheelDelta > 0 ? 1.2f : 1 / 1.2f);
                args.Handled = true;
            })
            .OnKeyDown((_, args) => MapKeyDown(args));
        var controls = HStack(4,
            Btn("MapZoomOut", "−", () => ZoomMap(mapSize / 2, 1 / 1.2f)).AutomationName("縮小"),
            Label($"{mapCamera.Zoom:P0}", 12).VAlign(VerticalAlignment.Center)
                .OnMount(item => zoomReadout = (Microsoft.UI.Xaml.Controls.TextBlock)item)
                .OnUnmount(item => { if (item == zoomReadout) zoomReadout = null; }),
            Btn("MapZoomIn", "＋", () => ZoomMap(mapSize / 2, 1.2f)).AutomationName("拡大"),
            Btn("MapFit", "全体", () => { FitMap(); InvalidateCamera(); }).ToolTip("図面全体を表示 (F)"))
            .Background(Theme.SolidBackground).CornerRadius(8).Padding(4).Margin(12)
            .HAlign(HorizontalAlignment.Left).VAlign(VerticalAlignment.Bottom);
        return Grid([Star()], [Star()], canvas, controls,
            mapSwapSource.HasValue ? Badge("入れ替える先の位牌位置をクリック　Esc で中止").Background(Theme.SolidBackground)
                .Padding(8).Margin(8).VAlign(VerticalAlignment.Top).HAlign(HorizontalAlignment.Center).IsHitTestVisible(false) :
            mapTool is not MapTool.Select ? Badge(mapTool switch
            {
                MapTool.Entrance => "入口をクリック　Esc で中止",
                MapTool.Facility => "施設の位置をクリック　Esc で中止",
                MapTool.Range => "選ぶ図形をドラッグで囲む　Esc で中止",
                MapTool.Grid => "マス目を作る範囲をドラッグ　Esc で中止",
                MapTool.Draw => "図面をクリック、またはドラッグして配置　Esc で中止",
                MapTool.Polygon => "角を順にクリック　始点をクリックまたは Enter で閉じる　Esc で中止",
                _ => "矢印の始点から終点へドラッグ　Esc で中止"
            })
                .Background(Theme.SolidBackground).Padding(8).Margin(8)
                .VAlign(VerticalAlignment.Top).HAlign(HorizontalAlignment.Center).IsHitTestVisible(false) : null);
    }

    private void FitMap()
    {
        mapFocus = null;
        mapFit = true;
        if (mapSize.X > 0 && mapSize.Y > 0)
            mapCamera = MapCamera.Fit(mapSize, new(0, 0, mapContent.CanvasWidth, mapContent.CanvasHeight));
    }

    private void FocusMapShape(MapRectangle box)
    {
        if (mapSize.X <= 0 || mapSize.Y <= 0) { mapFocus = box; return; }
        mapFocus = null;
        mapFit = false;
        mapCamera = MapCamera.Fit(mapSize, new(box.X - box.Width, box.Y - box.Height, box.Width * 3, box.Height * 3));
    }

    private void ZoomMap(Vector2 anchor, float factor)
    {
        mapFit = false;
        mapCamera = mapCamera.ZoomAt(anchor, factor);
        InvalidateCamera();
    }

    private void InvalidateCamera()
    {
        InvalidateMap();
        if (zoomReadout is not null) zoomReadout.Text = $"{mapCamera.Zoom:P0}";
    }

    private static bool MapKeyHeld(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;

    private void MapKeyDown(KeyRoutedEventArgs args, Guid? focusedShape = null)
    {
        if (Busy || mapPending || mapAction != MapAction.Draft) return;
        var control = MapKeyHeld(VirtualKey.Control);
        var shift = MapKeyHeld(VirtualKey.Shift);
        var key = args.Key;
        if (key == VirtualKey.Escape) EscapeMap();
        else if (mapDrag is not null) return;
        else if (key == VirtualKey.F && !control) FitMap();
        else if (key is VirtualKey.Add or (VirtualKey)187) ZoomMap(mapSize / 2, 1.2f);
        else if (key is VirtualKey.Subtract or (VirtualKey)189) ZoomMap(mapSize / 2, 1 / 1.2f);
        else if (key == VirtualKey.Tab && !control && !focusedShape.HasValue)
        {
            var order = mapHistory.Current.Where(IsMapTarget).Select(s => s.ShapeId).ToArray();
            if (order.Length == 0) return;
            var i = Array.IndexOf(order, mapSelection ?? Guid.Empty);
            var next = i < 0 ? shift ? order.Length - 1 : 0 : (i + (shift ? -1 : 1) + order.Length) % order.Length;
            SelectMapShape(order[next]);
            if (MapShape is { } target)
            {
                var box = target.VisualBounds();
                var center = mapCamera.Screen(box.X + box.Width / 2, box.Y + box.Height / 2);
                if (center.X < 0 || center.X > mapSize.X || center.Y < 0 || center.Y > mapSize.Y)
                {
                    mapFit = false;
                    mapCamera = mapCamera with { Pan = mapCamera.Pan + mapSize / 2 - center };
                }
            }
        }
        else if (MapEditable && key == VirtualKey.F2)
        {
            if (focusedShape.HasValue) SelectMapShape(focusedShape);
            EditMapLabel();
        }
        else if (MapEditable && key is VirtualKey.Delete or VirtualKey.Back) RemoveSelection();
        else if (MapEditable && control && key == VirtualKey.D) DuplicateSelection();
        else if (MapEditable && control && key == VirtualKey.C) mapClipboard = SelectionCopies();
        else if (MapEditable && control && key == VirtualKey.V)
            PasteShapes(mapClipboard, mapPointer is { } at ? MapWorld(at) : null);
        else if (MapEditable && control && key == VirtualKey.A) SelectAllShapes();
        else if (key is VirtualKey.Z or VirtualKey.Y && control) MoveMapHistory(key == VirtualKey.Y || shift);
        else if (mapTool == MapTool.Polygon && key == VirtualKey.Enter) ClosePolygon();
        else if (key == VirtualKey.Enter)
        {
            SelectMapShape(focusedShape ?? mapSelection ?? mapHistory.Current.FirstOrDefault(IsMapTarget)?.ShapeId, true);
            mapTab = 0;
            mapInspector = true;
        }
        else
        {
            var delta = key switch
            {
                VirtualKey.Left => -Vector2.UnitX,
                VirtualKey.Right => Vector2.UnitX,
                VirtualKey.Up => -Vector2.UnitY,
                VirtualKey.Down => Vector2.UnitY,
                _ => Vector2.Zero
            };
            if (delta == Vector2.Zero) return;
            if (shift && !control) delta *= 10;
            if (control && !shift)
            {
                mapFit = false;
                mapCamera = mapCamera with { Pan = mapCamera.Pan - delta * 24 };
            }
            else if (focusedShape.HasValue && focusedShape != mapSelection)
                SelectMapShape(focusedShape, true);
            else if (MapEditable && MapMarker is { } marker)
                MoveFacility(marker.Id, p => new(p.X + delta.X, p.Y + delta.Y));
            else if (MapEditable && mapSelected.Count > 1 && !control)
                MoveSelection(delta.X, delta.Y);
            else if (MapEditable && MapShape is { } shape && mapSelected.Count == 1 && IsMapTarget(shape))
            {
                var mode = control && shift ? MapHandle.Right | MapHandle.Bottom : MapHandle.Move;
                ChangeMapBounds(shape.ShapeId, MapGeometry.Drag(shape, mode, delta,
                    mapContent.CanvasWidth, mapContent.CanvasHeight).Bounds);
            }
            else if (mapHistory.Current.Count > 0)
            {
                var shapes = mapHistory.Current;
                var index = shapes.TakeWhile(s => s.ShapeId != mapSelection).Count();
                var next = index == shapes.Count ? 0 : (index + (delta.X + delta.Y > 0 ? 1 : -1) + shapes.Count) % shapes.Count;
                SelectMapShape(shapes[next].ShapeId, true);
            }
        }
        args.Handled = true;
        Changed();
        InvalidateMap();
    }

    private static Vector2 MapPosition(PointerPoint point) => new((float)point.Position.X, (float)point.Position.Y);

    private void MapPressed(object sender, PointerRoutedEventArgs args)
    {
        if (Busy || mapDrag is not null || mapPending || mapAction != MapAction.Draft) return;
        var canvas = (CanvasAnimatedControl)sender;
        var pointer = args.GetCurrentPoint(canvas);
        mapPointer = MapPosition(pointer);
        if (!pointer.Properties.IsLeftButtonPressed) return;
        canvas.Focus(FocusState.Pointer);
        var point = MapPosition(pointer);
        var tool = MapKeyHeld(VirtualKey.Space) ? MapTool.Pan : mapTool;
        if (tool == MapTool.Select && MapEditable && MapKeyHeld(VirtualKey.Shift) &&
            (MapShape is not { } active || MapGeometry.HitHandle(mapCamera, active.Bounds, point, active.RotationDegrees) != MapHandle.Rotate))
            tool = MapTool.Range;
        if (tool == MapTool.Polygon)
        {
            AddCorner(point);
            args.Handled = true;
            return;
        }
        if (mapSwapSource is { } previous && MapEditable)
        {
            var target = ShapeIndex.Hit(mapCamera, point, IsMapTarget);
            if (target?.BurialSpaceId is { } other && previous != other && TabletSlot(target))
            {
                CancelMapTool();
                SwapMapTablets(previous, other);
            }
            args.Handled = true;
            return;
        }
        if (tool == MapTool.Select && MapEditable && mapStructures &&
            MapGeometry.HitMarker(mapCamera, point, mapHistory.Markers) is { } marker)
        {
            SelectMarker(marker);
            tool = MapTool.Marker;
        }
        MapShapeDraft? shape = null;
        var handle = MapHandle.Move;
        var vertex = -1;
        if (tool == MapTool.Select)
        {
            if (MapEditable && mapSelected.Count == 1 && MapShape is { } selected && IsMapTarget(selected))
            {
                if (EditingVertices) vertex = MapGeometry.HitVertex(mapCamera, selected, point);
                else handle = MapGeometry.HitHandle(mapCamera, selected.Bounds, point, selected.RotationDegrees);
            }
            shape = handle != MapHandle.Move || vertex >= 0 ? MapShape : ShapeIndex.Hit(mapCamera, point, InMapLayer);
            if (shape is null) tool = MapTool.Pan;
            else if (MapEditable && MapKeyHeld(VirtualKey.Control))
            {
                ToggleShape(shape.ShapeId);
                args.Handled = true;
                return;
            }
            else if (vertex >= 0)
            {
                mapVertex = vertex;
                tool = MapTool.Vertex;
            }
            else if (mapSelected.Count > 1 && mapSelected.Contains(shape.ShapeId)) shape = MapShape;
            else SelectMapShape(shape.ShapeId);
        }
        if (canvas.CapturePointer(args.Pointer))
            mapDrag = new(args.Pointer.PointerId, tool, point, point, mapCamera, shape, handle, vertex);
        args.Handled = true;
        Changed();
    }

    private void MapMoved(object sender, PointerRoutedEventArgs args)
    {
        var canvas = (CanvasAnimatedControl)sender;
        var point = MapPosition(args.GetCurrentPoint(canvas));
        mapPointer = point;
        if (mapDrag is not { } drag)
        {
            UpdateMapCursor(canvas, point);
            if (mapTool == MapTool.Polygon) InvalidateMap();
            return;
        }
        if (drag.PointerId != args.Pointer.PointerId || Busy) return;
        mapDrag = drag with { Point = point };
        if (drag.Tool == MapTool.Pan)
        {
            mapFit = false;
            mapCamera = drag.Camera with { Pan = drag.Camera.Pan + point - drag.Start };
        }
        InvalidateMap();
        args.Handled = true;
    }

    private void MapReleased(object sender, PointerRoutedEventArgs args)
    {
        if (mapDrag is not { } drag || drag.PointerId != args.Pointer.PointerId) return;
        var canvas = (CanvasAnimatedControl)sender;
        drag = drag with { Point = MapPosition(args.GetCurrentPoint(canvas)) };
        mapDrag = null;
        canvas.ReleasePointerCapture(args.Pointer);
        args.Handled = true;
        if (Busy) return;
        if (MapEditable && drag.Tool == MapTool.Range)
        {
            SelectMapShapes(ShapeIndex.Enclosed(drag.Camera, drag.Start, drag.Point, IsMapTarget));
            mapTool = MapTool.Select;
            mapTab = 0;
            mapInspector = true;
        }
        else if (MapEditable && drag.Tool == MapTool.Draw && mapDrop is { } drop)
        {
            CancelMapTool();
            PlaceMapShape(drop.Preset, MapGuidePoint(drag, drag.Point), drop.Space, drop.Marker, DrawnBox(drag));
        }
        else if (MapEditable && drag.Tool == MapTool.Grid)
        {
            var area = DrawnBox(drag);
            if (area.HasValue) OpenGrid(area: area);
            else Error = "マス目を作る範囲をドラッグしてください。";
        }
        else if (MapEditable && drag.Tool == MapTool.Marker && MapMarker is { } marker)
        {
            if (Vector2.DistanceSquared(drag.Point, drag.Start) > 4)
                ChangeMarker(marker with { Position = MapGuidePoint(drag, drag.Point) });
        }
        else if (MapEditable && drag.Tool == MapTool.Facility)
            PlaceFacility(MapGuidePoint(drag, drag.Point));
        else if (EditingVertices && drag is { Tool: MapTool.Vertex, Shape: { } polygon } && polygon == MapShape)
        {
            if (Vector2.DistanceSquared(drag.Point, drag.Start) > 4)
                EditVertex(polygon, drag.Vertex, _ => MapGeometry.Vertex(drag.Camera, polygon, drag.Point));
        }
        else if (drag.Tool == MapTool.Select && drag.Shape is { } shape && shape == MapShape)
        {
            if (MapEditable && Vector2.DistanceSquared(drag.Point, drag.Start) > 4)
            {
                if (drag.Handle == MapHandle.Rotate)
                    ChangeMapShape(shape with { RotationDegrees = RotationFor(drag) });
                else if (SwapTarget(drag) is { } other)
                {
                    try { mapHistory.Swap(shape.ShapeId, other.ShapeId); MapEdited(); }
                    catch (DomainValidationException) { Error = "図面に収まる位置に移動してください。"; }
                }
                else
                {
                    var next = MapPlacementFor(drag).Bounds;
                    if (mapSelected.Count > 1) MoveSelection(next.X - shape.Bounds.X, next.Y - shape.Bounds.Y);
                    else ChangeMapBounds(shape.ShapeId, next);
                }
            }
            else if (mapTab != 3) mapTab = 0;
        }
        else if (drag.Tool == MapTool.Pan && Vector2.DistanceSquared(drag.Point, drag.Start) < 4)
            SelectMapShape(null);
        else if (drag.Tool is MapTool.Arrow or MapTool.Entrance)
        {
            var start = MapGuidePoint(drag, drag.Start);
            var end = MapGuidePoint(drag, drag.Point);
            if (drag.Tool == MapTool.Entrance)
                mapGuide = mapGuide with { Entrance = end };
            else if (start != end)
                mapGuide = mapGuide with { Start = start, End = end };
            else
            {
                Error = "矢印の始点から終点までドラッグしてください。";
                Changed();
                return;
            }
            mapTool = MapTool.Select;
            mapInspector = true;
            Error = "";
        }
        Changed();
        InvalidateMap();
    }

    private void MapCancelled(object sender, PointerRoutedEventArgs args)
    {
        if (mapDrag?.PointerId != args.Pointer.PointerId) return;
        mapDrag = null;
        InvalidateMap();
        Changed();
    }

    private MapPlacement MapPlacementFor(MapDrag drag) => MapGeometry.Drag(drag.Shape!, drag.Handle,
        (drag.Point - drag.Start) / drag.Camera.Zoom, mapContent.CanvasWidth, mapContent.CanvasHeight,
        drag.Camera.GridStep, MapKeyHeld(VirtualKey.Menu) ? 0 : 6 / drag.Camera.Zoom, mapHistory.Current, mapSelected);

    private static double RotationFor(MapDrag drag) =>
        MapGeometry.Rotation(drag.Camera, drag.Shape!.Bounds, drag.Point, MapKeyHeld(VirtualKey.Shift));

    private MapShapeDraft? SwapTarget(MapDrag drag)
    {
        if (drag is not { Tool: MapTool.Select, Shape.Role: MapShapeRole.Slot, Handle: MapHandle.Move } ||
            mapSelected.Count != 1 || MapKeyHeld(VirtualKey.Menu)) return null;
        var other = ShapeIndex.Hit(drag.Camera, drag.Point,
            s => s.ShapeId != drag.Shape.ShapeId && s.Role == MapShapeRole.Slot);
        if (other is null) return null;
        var box = other.Bounds;
        var center = drag.Camera.Screen(box.X + box.Width / 2, box.Y + box.Height / 2);
        var radius = Math.Clamp(Math.Min(box.Width, box.Height) * drag.Camera.Zoom / 3, 5, 32);
        return Vector2.DistanceSquared(center, drag.Point) <= radius * radius ? other : null;
    }

    private MapRectangle? DrawnBox(MapDrag drag)
    {
        var from = MapGuidePoint(drag, drag.Start);
        var to = MapGuidePoint(drag, drag.Point);
        var width = Math.Abs(from.X - to.X);
        var height = Math.Abs(from.Y - to.Y);
        if (width * drag.Camera.Zoom < 4 || height * drag.Camera.Zoom < 4) return null;
        return new(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y), width, height);
    }

    private MapPoint MapGuidePoint(MapDrag drag, Vector2 point)
    {
        var local = drag.Camera.World(point);
        return new(Math.Clamp(local.X, 0, mapContent.CanvasWidth), Math.Clamp(local.Y, 0, mapContent.CanvasHeight));
    }
}
