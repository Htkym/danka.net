using System.Numerics;
using CsCheck;
using Danka.NET.Domain.Maps;
using Danka.NET.UI.WinUI;

namespace Danka.NET.UI.Tests;

public sealed class MapGeometryTests
{
    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void HitUsesTheTopmostShapeAtTheSameDipBeforeAndAfterWheelZoom(float scale)
    {
        var back = new MapShapeDraft(Guid.NewGuid(), new(10, 20, 100, 80), null, null, 1);
        var front = new MapShapeDraft(Guid.NewGuid(), new(40, 50, 50, 40), null, null, 2);
        var viewport = new MapCamera(2, new(80, -10));
        var index = new MapShapeIndex([front, back], 200, 200);
        var devicePoint = new Vector2(180, 110) * scale;
        var pointer = devicePoint / scale;
        foreach (var camera in new[] { viewport, viewport.ZoomAt(pointer, 1.25f) })
        {
            Assert.Equal(pointer, camera.Screen(50, 60));
            Assert.InRange(Vector2.Distance(camera.World(pointer), new(50, 60)), 0, 0.001f);
            Assert.Same(front, index.Hit(camera, pointer));
            Assert.Same(back, index.Hit(camera, camera.Screen(30, 50)));
            Assert.Null(index.Hit(camera, camera.Screen(9, 50)));
        }
    }

    [Fact]
    public void LockedShapesRequireExplicitHitAndMarkersUseScreenRadius()
    {
        var camera = new MapCamera(2, new(1, 10));
        var locked = new MapShapeDraft(Guid.NewGuid(), new(10, 10, 40, 30), null, null, 1, IsLocked: true);
        var back = locked with { ShapeId = Guid.NewGuid(), ZIndex = 0, IsLocked = false };
        var index = new MapShapeIndex([back, locked], 100, 100);
        var point = camera.Screen(20, 20);
        Assert.Equal(back, index.Hit(camera, point));
        Assert.Equal(locked, index.Hit(camera, point, includeLocked: true));
        Assert.Null(index.Hit(camera, point, shape => shape.ZIndex == 1));
        Assert.Equal([back.ShapeId], index.Enclosed(camera, Vector2.Zero, camera.Screen(100, 100)));
        var marker = new MapMarkerDraft(Guid.NewGuid(), FacilityKind.Entrance, new(20, 20));
        Assert.Equal(marker, MapGeometry.HitMarker(camera, point + new Vector2(14, 0), [marker]));
        Assert.Null(MapGeometry.HitMarker(camera, point + new Vector2(11, 11), [marker]));
    }

    [Fact]
    public void RotateHandleStaysTwentyDipsOutsideAndShiftSnapsToFifteenDegrees()
    {
        var camera = new MapCamera(2, new(1, 10));
        var box = new MapRectangle(10, 10, 40, 20);
        var handle = MapGeometry.HandlePoint(camera, box, MapHandle.Rotate, 90);
        Assert.Equal(camera.Screen(50, 20), handle);
        Assert.Equal(MapHandle.Rotate, MapGeometry.HitHandle(camera, box, handle, 90));
        var point = MapGeometry.HandlePoint(camera, box, MapHandle.Rotate, 341);
        Assert.Equal(341, MapGeometry.Rotation(camera, box, point, false), 4);
        Assert.Equal(345, MapGeometry.Rotation(camera, box, point, true));
    }

    [Fact]
    public void NearbyCentersAndEdgesSnapForMovesAndResizesUnlessDisabled()
    {
        var shape = new MapShapeDraft(Guid.NewGuid(), new(5, 10, 10, 10), null, null, 0);
        var other = shape with { ShapeId = Guid.NewGuid(), Bounds = new(60, 40, 20, 30) };
        var move = MapGeometry.Drag(shape, MapHandle.Move, new(58, 42), 100, 100, 10, 3, [other]);
        Assert.Equal(new MapRectangle(65, 50, 10, 10), move.Bounds);
        Assert.Equal(70, move.GuideX);
        Assert.Equal(55, move.GuideY);
        var resize = MapGeometry.Drag(shape, MapHandle.Right, new(44, 0), 100, 100, 0, 3, [other]);
        Assert.Equal(55, resize.Bounds.Width);
        Assert.Equal(60, resize.GuideX);
        var free = MapGeometry.Drag(shape, MapHandle.Right, new(44, 0), 100, 100, 10, 0, [other]);
        Assert.Equal(54, free.Bounds.Width);
        Assert.Null(free.GuideX);
    }

    [Fact]
    public void RotatedHandlesStayOnTheirEdgesAndTheOppositeEdgeRemainsFixed()
    {
        var camera = new MapCamera(2, new(15, 20));
        var shape = new MapShapeDraft(Guid.NewGuid(), new(30, 40, 40, 20), null, null, 2, 90);
        var handle = MapGeometry.HitHandle(camera, shape.Bounds, camera.Screen(50, 70), 90);
        Assert.Equal(MapHandle.Right, handle);
        Assert.Equal(2, MapGeometry.CursorAxis(handle, 90));
        var edit = MapGeometry.Drag(shape, handle, new(0, 10), 100, 100);
        Assert.Equal(camera.Screen(50, 30), MapGeometry.HandlePoint(camera, edit.Bounds, MapHandle.Left, 90));
        Assert.Equal(camera.Screen(50, 80), MapGeometry.HandlePoint(camera, edit.Bounds, MapHandle.Right, 90));
        Assert.True(MapGeometry.Drag(shape, MapHandle.Move, new(0, 100), 100, 100).Bounds.Fits(100, 100, 90, null));
    }

    [Fact]
    public void HitAndRangeSelectionConsiderRotationAndTheCutoutInAnL()
    {
        var camera = new MapCamera(1.5f, new(20, 8));
        var shape = new MapShapeDraft(Guid.NewGuid(), new(10, 10, 40, 40), null, null, 0, 0,
            new([new(0, 0), new(1, 0), new(1, 0.5), new(0.5, 0.5), new(0.5, 1), new(0, 1)]));
        var rotated = new MapShapeDraft(Guid.NewGuid(), new(55, 50, 40, 10), null, null, 1, 90);
        var index = new MapShapeIndex([shape, rotated], 100, 100);
        Assert.Null(index.Hit(camera, camera.Screen(45, 45)));
        Assert.Same(shape, index.Hit(camera, camera.Screen(45, 15)));
        Assert.Same(rotated, index.Hit(camera, camera.Screen(75, 38)));
        Assert.Equal(3, MapGeometry.HitVertex(camera, shape, camera.Screen(30, 30)));
        Assert.Equal(new MapPoint(0.5, 0.5), MapGeometry.Vertex(camera, shape, camera.Screen(30, 30)));
        Assert.Equal([shape.ShapeId], index.Enclosed(camera, camera.Screen(100, 65), camera.Screen(0, 0)));
        Assert.Equal(2, index.Enclosed(camera, camera.Screen(0, 0), camera.Screen(95, 80)).Count);
    }

    [Fact]
    public void LabelStaysInsideTheCutoutPlotDuringRotationTranslationAndResize()
    {
        Gen.Int[0, 3599].Sample(tenths =>
        {
            var shape = new MapShapeDraft(Guid.NewGuid(), new(10, 10, 42, 38), null, null, 0, tenths / 10d,
                new([new(0.2, 0), new(1, 0), new(1, 0.5), new(0.5, 0.5), new(0.5, 1), new(0, 1)]));
            var index = new MapShapeIndex([shape], 150, 150);
            foreach (var box in new[] { shape.Bounds, new(35, 60, 42, 38), new(35, 60, 36, 49) })
            {
                var plot = shape with { Bounds = box };
                var label = index.VisibleBounds(shape, box, label: true);
                Assert.True(label.Width * 3 >= 16 && label.Height * 3 >= 16);
                foreach (var x in new[] { 0.01, 0.5, 0.99 })
                    foreach (var y in new[] { 0.01, 0.5, 0.99 })
                        Assert.True(plot.Contains(new(label.X + x * label.Width, label.Y + y * label.Height)));
            }
        }, iter: 250);
    }

    [Fact]
    public void Viewport_keeps_overlapping_shapes_in_stable_paint_order_and_includes_the_drag_preview()
    {
        var back = new MapShapeDraft(Guid.NewGuid(), new(10, 10, 180, 180), null, null, 0);
        var front = new MapShapeDraft(Guid.NewGuid(), new(85, 85, 70, 70), null, null, 8);
        var peer = front with { ShapeId = Guid.NewGuid() };
        var other = new MapShapeDraft(Guid.NewGuid(), new(240, 210, 5, 5), null, null, 1);
        var index = new MapShapeIndex([front, back, other, peer], 260, 260);
        var camera = new MapCamera(2, new(-160, -160));

        Assert.Equal([back, front, peer], index.InView(camera, new(140), null).ToArray());
        Assert.Equal([back, other, front, peer], index.InView(camera, new(140), new HashSet<Guid> { other.ShapeId }).ToArray());
        Assert.Equal([other], index.InView(camera with { Pan = new(-480, -420) }, new(10), null).ToArray());
    }

    [Fact]
    public void SpatialIndexPreservesEveryVisibleOrDraggedShapeInPaintOrderAcrossCameraChanges()
    {
        var box = Gen.Select(Gen.Int[0, 960], Gen.Int[0, 960], Gen.Int[1, 64], Gen.Int[1, 64], Gen.Int[0, 8]);
        var view = Gen.Select(Gen.Int[-2048, 64], Gen.Int[-2048, 64], Gen.Int[-1, 2], Gen.Int[1, 800], Gen.Int[1, 800]);
        Gen.Select(box.Array[1, 80], view.Array[2, 6]).Sample((boxes, views) =>
        {
            var shapes = boxes.Select((item, i) =>
            {
                var (x, y, w, h, z) = item;
                return new MapShapeDraft(new Guid(i + 1, 0, 0, new byte[8]), new(x, y, w, h), null, null, z);
            }).ToArray();
            var index = new MapShapeIndex(shapes, 1024, 1024);
            foreach (var (x, y, scale, width, height) in views)
            {
                var zoom = MathF.Pow(2, scale);
                HashSet<Guid> drag = [shapes[0].ShapeId, shapes[^1].ShapeId];
                bool Visible(MapShapeDraft shape)
                {
                    var b = shape.Bounds;
                    return drag.Contains(shape.ShapeId) || b.X * zoom + x <= width && (b.X + b.Width) * zoom + x >= 0
                        && b.Y * zoom + y <= height && (b.Y + b.Height) * zoom + y >= 0;
                }

                var visible = index.InView(new(zoom, new(x, y)), new(width, height), drag).ToArray();
                Assert.Equal(shapes.Where(Visible).OrderBy(s => s.ZIndex), visible.Where(Visible));
            }
        }, iter: 250);
    }

    [Fact]
    public void AllEightHandlesResizeOnlyTheirOwnEdgesAndStayInsideCanvas()
    {
        var camera = new MapCamera(2, new(100, 50));
        var box = new MapRectangle(20, 20, 60, 40);
        (Vector2 Dip, MapRectangle Resized)[] cases =
        [
            (new(140, 90), new(26, 24, 54, 36)), (new(200, 90), new(20, 24, 60, 36)),
            (new(260, 90), new(20, 24, 66, 36)), (new(260, 130), new(20, 20, 66, 40)),
            (new(260, 170), new(20, 20, 66, 44)), (new(200, 170), new(20, 20, 60, 44)),
            (new(140, 170), new(26, 20, 54, 44)), (new(140, 130), new(26, 20, 54, 40))
        ];
        foreach (var (dip, resized) in cases)
        {
            var handle = MapGeometry.HitHandle(camera, box, dip + new Vector2(3, 2));
            Assert.Equal(dip, MapGeometry.HandlePoint(camera, box, handle));
            Assert.Equal(resized, MapGeometry.Drag(box, handle, new(6, 4), 100, 100).Bounds);
            foreach (var delta in new[] { new Vector2(-200), new Vector2(200) })
                Assert.Empty(MapGeometry.Drag(box, handle, delta, 100, 100).Bounds.Validate(100, 100));
        }
    }

    [Fact]
    public void FitCentersADiagnosticAndAnimatedDragCommitsOneUndoableEdit()
    {
        var shape = new MapShapeDraft(Guid.NewGuid(), new(40, 30, 80, 60), Guid.NewGuid(), Guid.NewGuid(), 0);
        var camera = MapCamera.Fit(new(448, 348), shape.Bounds);
        Assert.Equal(new Vector2(224, 174), camera.Screen(80, 60));
        var history = new MapEditHistory(400, 300, [shape]);
        var target = MapGeometry.Drag(shape.Bounds, MapHandle.Move, new(19, 27), 400, 300, 10, 2);
        Assert.Equal(60d, target.GuideX);
        Assert.Null(target.GuideY);
        Assert.Equal(new MapRectangle(60, 57, 80, 60), target.Bounds);
        history.Apply([shape with { Bounds = target.Bounds }]);
        Assert.Null(Assert.Single(history.Current).VerificationRecordId);
        Assert.True(history.Undo());
        Assert.Equal(shape, Assert.Single(history.Current));
        Assert.False(history.CanUndo);
        Assert.True(history.Redo());
        Assert.Equal(target.Bounds, Assert.Single(history.Current).Bounds);
    }
}
