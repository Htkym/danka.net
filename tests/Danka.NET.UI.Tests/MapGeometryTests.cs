using System.Numerics;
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
        var devicePoint = new Vector2(180, 110) * scale;
        var pointer = devicePoint / scale;
        foreach (var camera in new[] { viewport, viewport.ZoomAt(pointer, 1.25f) })
        {
            Assert.Equal(pointer, camera.Screen(50, 60));
            Assert.InRange(Vector2.Distance(camera.World(pointer), new(50, 60)), 0, 0.001f);
            Assert.Same(front, MapGeometry.HitShape(camera, [front, back], pointer));
            Assert.Same(back, MapGeometry.HitShape(camera, [front, back], camera.Screen(30, 50)));
            Assert.Null(MapGeometry.HitShape(camera, [front, back], camera.Screen(9, 50)));
        }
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
        Assert.Equal([back, other, front, peer], index.InView(camera, new(140), other.ShapeId).ToArray());
        Assert.Equal([other], index.InView(camera with { Pan = new(-480, -420) }, new(10), null).ToArray());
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
