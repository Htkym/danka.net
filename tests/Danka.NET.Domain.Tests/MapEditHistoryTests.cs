using CsCheck;
using Danka.NET.Domain.Common;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Maps;

namespace Danka.NET.Domain.Tests;

public sealed class MapEditHistoryTests
{
    [Fact]
    public void GridIsOneUndoStepAndRefusesInconsistentLinksOrSpacing()
    {
        var history = new MapEditHistory(100, 80, []);
        var ids = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();
        Assert.Throws<DomainValidationException>(() => history.AddGrid(2, 3, 25, ids));
        Assert.Throws<DomainValidationException>(() => history.AddGrid(2, 3, 5, ids[..5]));
        history.AddGrid(2, 3, 5, ids);
        Assert.Equal(6, history.Current.Count);
        Assert.Equal(ids[3], history.Current[3].BurialSpaceId);
        Assert.Equal(new MapRectangle(5, 42.5, 80d / 3, 32.5), history.Current[3].Bounds);
        Assert.True(history.Undo());
        Assert.Empty(history.Current);
        Assert.False(history.CanUndo);
        history.AddGrid(1, 2, new MapRectangle(30, 20, 60, 40), null, rightToLeft: true, labels: ["A1", "A2"]);
        Assert.Equal("A1", history.Current.MaxBy(s => s.Bounds.X)!.LabelRaw);
        Assert.True(history.Undo());
        Assert.Empty(history.Current);
    }

    [Fact]
    public void GridKeepsEverySlotInsideTheRotatedFrameWithoutOverlap()
    {
        Gen.Select(Gen.Int[1, 8], Gen.Int[1, 16], Gen.Int[4, 400], Gen.Int[4, 400], Gen.Int[0, 359], Gen.Bool)
            .Sample((rows, columns, width, height, angle, reverse) =>
            {
                var frame = new MapRectangle(300, 320, width, height);
                var history = new MapEditHistory(1000, 1000, []);
                history.AddGrid(rows, columns, frame, null, reverse, angle);
                Assert.Equal(rows * columns, history.Current.Count);
                var cells = new List<MapRectangle>();
                foreach (var shape in history.Current)
                {
                    Assert.Equal(MapShapeRole.Slot, shape.Role);
                    var corners = shape.Bounds.Outline(shape.RotationDegrees, null).Select(p => frame.Rotate(p, -angle)).ToArray();
                    Assert.All(corners, p => Assert.True(frame.Contains(p)));
                    var cell = new MapRectangle(corners.Min(p => p.X), corners.Min(p => p.Y), shape.Bounds.Width, shape.Bounds.Height);
                    foreach (var prior in cells)
                        Assert.True(cell.X > prior.X + prior.Width || prior.X > cell.X + cell.Width
                            || cell.Y > prior.Y + prior.Height || prior.Y > cell.Y + cell.Height);
                    cells.Add(cell);
                }
                if (columns > 1) Assert.Equal(reverse, cells[0].X > cells[1].X);
            }, iter: 600);
    }

    [Fact]
    public void LockedFrameRejectsRemovalAndMovementUntilExplicitlyUnlocked()
    {
        var frame = Shape(20) with { Role = MapShapeRole.Structure, IsLocked = true };
        var history = new MapEditHistory(100, 100, [frame]);
        Assert.Throws<DomainValidationException>(() => history.Apply([]));
        Assert.Throws<DomainValidationException>(() => history.Apply([frame with { Bounds = new(30, 20, 50, 50), IsLocked = false }]));
        Assert.False(history.CanUndo);
        history.Apply([frame with { IsLocked = false }]);
        history.Apply([]);
        Assert.True(history.Undo());
        Assert.True(history.Undo());
        Assert.Equal(frame, Assert.Single(history.Current));
    }

    [Fact]
    public void PasteAndSwapKeepAssignmentsUniqueAndUndoAsSingleEdits()
    {
        var a = Shape(10, Guid.NewGuid(), Guid.NewGuid()) with { LabelRaw = "A" };
        var b = Shape(30, Guid.NewGuid(), Guid.NewGuid());
        var history = new MapEditHistory(100, 100, [a, b]);
        history.Swap(a.ShapeId, b.ShapeId);
        Assert.Equal(b.Bounds, history.Current[0].Bounds);
        Assert.Equal(a.BurialSpaceId, history.Current[0].BurialSpaceId);
        Assert.Null(history.Current[1].VerificationRecordId);
        var copies = history.Paste([a, b], new(0, 10));
        Assert.Equal("A", copies[0].LabelRaw);
        Assert.All(copies, shape => { Assert.Null(shape.BurialSpaceId); Assert.Null(shape.VerificationRecordId); });
        Assert.True(history.Undo());
        Assert.Equal(2, history.Current.Count);
        Assert.True(history.Undo());
        Assert.Equal([a, b], history.Current);
    }

    [Fact]
    public void AlignmentUsesVisibleExtentsAndOnlyInvalidatesMovedShapes()
    {
        var shapes = new[]
        {
            new MapShapeDraft(Guid.NewGuid(), new(10, 10, 10, 20), null, Guid.NewGuid(), 0, 90),
            new MapShapeDraft(Guid.NewGuid(), new(40, 40, 10, 10), null, Guid.NewGuid(), 1),
            new MapShapeDraft(Guid.NewGuid(), new(80, 75, 15, 15), null, Guid.NewGuid(), 2)
        };
        var history = new MapEditHistory(100, 100, shapes);
        var ids = shapes.Select(shape => shape.ShapeId).ToHashSet();
        foreach (var direction in Enum.GetValues<MapAlignment>())
        {
            history.Align(ids, direction);
            var bounds = history.Current.Select(shape => shape.VisualBounds()).ToArray();
            switch (direction)
            {
                case MapAlignment.Left: Assert.All(bounds, box => Assert.Equal(5, box.X, 8)); break;
                case MapAlignment.Top: Assert.All(bounds, box => Assert.Equal(15, box.Y, 8)); break;
                case MapAlignment.Right: Assert.All(bounds, box => Assert.Equal(95, box.X + box.Width, 8)); break;
                case MapAlignment.Bottom: Assert.All(bounds, box => Assert.Equal(90, box.Y + box.Height, 8)); break;
                case MapAlignment.HorizontalCenter: Assert.All(bounds, box => Assert.Equal(50, box.X + box.Width / 2, 8)); break;
                case MapAlignment.VerticalCenter: Assert.All(bounds, box => Assert.Equal(52.5, box.Y + box.Height / 2, 8)); break;
                case MapAlignment.SameSize: Assert.All(history.Current, item => Assert.Equal(20, item.Bounds.Height)); break;
                case MapAlignment.HorizontalSpacing: Assert.Equal(47.5, bounds[1].X, 8); break;
                case MapAlignment.VerticalSpacing: Assert.Equal(45, bounds[1].Y, 8); break;
            }
            Assert.Null(history.Current[1].VerificationRecordId);
            if (direction is MapAlignment.HorizontalCenter or MapAlignment.VerticalCenter)
                Assert.All(history.Current, item => Assert.Null(item.VerificationRecordId));
            else Assert.Contains(history.Current, item => item.VerificationRecordId is not null);
            Assert.True(history.Undo());
        }
    }

    [Fact, Trait("Acceptance", "T-MAP-09")]
    public void Replacing_a_shape_id_cannot_transfer_its_verification()
    {
        var source = Shape(10, verificationRecordId: Guid.NewGuid());
        var history = new MapEditHistory(100, 100, [source]);
        history.Apply([source with { ShapeId = Guid.NewGuid() }]);
        Assert.Null(Assert.Single(history.Current).VerificationRecordId);
        Assert.True(history.Undo());
        Assert.Equal(source, Assert.Single(history.Current));
    }

    [Fact]
    [Trait("Acceptance", "T-MAP-02")]
    public void Viewport_transforms_between_local_and_screen_coordinates()
    {
        var viewport = new MapViewport(2, new MapPoint(10, 20));

        var screen = viewport.ToScreen(new(120, 80));

        Assert.Equal(new MapPoint(250, 180), screen);
        Assert.Equal(new MapPoint(120, 80), viewport.ToLocal(screen));
    }

    [Fact]
    [Trait("Acceptance", "T-MAP-03")]
    public void Rectangle_rejects_nonfinite_outside_and_overflow_values()
    {
        Assert.NotEmpty(new MapRectangle(0, 0, 0, 1).Validate(100, 100));
        Assert.NotEmpty(new MapRectangle(-1, 0, 1, 1).Validate(100, 100));
        Assert.NotEmpty(new MapRectangle(double.MaxValue, 0, double.MaxValue, 1).Validate(double.MaxValue, 100));
        Assert.Throws<DomainValidationException>(() => new MapViewport(0, new(0, 0)).ToScreen(new(1, 1)));
    }

    [Fact]
    [Trait("Acceptance", "T-MAP-04")]
    public void Duplicate_creates_unlinked_unverified_shape_and_leaves_source_unchanged()
    {
        var source = Shape(10, burialSpaceId: Guid.NewGuid(), verificationRecordId: Guid.NewGuid());
        var history = new MapEditHistory(100, 100, [source]);
        var newId = Guid.NewGuid();

        history.Duplicate(source.ShapeId, newId, new(5, 6));

        Assert.Equal(source, history.Current.Single(shape => shape.ShapeId == source.ShapeId));
        var duplicate = history.Current.Single(shape => shape.ShapeId == newId);
        Assert.Equal(new MapRectangle(15, 16, 10, 10), duplicate.Bounds);
        Assert.Null(duplicate.BurialSpaceId);
        Assert.Null(duplicate.VerificationRecordId);
    }

    [Fact]
    [Trait("Acceptance", "T-MAP-05")]
    [Trait("Acceptance", "T-MAP-09")]
    public void Editing_invalidates_verification_and_undo_redo_restore_the_complete_snapshot()
    {
        var source = Shape(10, verificationRecordId: Guid.NewGuid());
        var history = new MapEditHistory(100, 100, [source]);
        var moved = source with { Bounds = new MapRectangle(20, 10, 10, 10) };

        history.Apply([moved]);

        Assert.Null(history.Current.Single().VerificationRecordId);
        Assert.True(history.Undo());
        Assert.Equal(source, history.Current.Single());
        Assert.True(history.Redo());
        Assert.Null(history.Current.Single().VerificationRecordId);
    }

    [Fact]
    [Trait("Acceptance", "T-MAP-05")]
    [Trait("Acceptance", "T-MAP-07")]
    public void Failed_apply_does_not_change_history_and_new_edit_clears_redo()
    {
        var source = Shape(10, burialSpaceId: Guid.NewGuid());
        var history = new MapEditHistory(100, 100, [source]);
        var changed = source with { Bounds = new MapRectangle(20, 10, 10, 10) };
        history.Apply([changed]);
        Assert.True(history.Undo());

        Assert.Throws<DomainValidationException>(() => history.Apply([source, source with { ShapeId = Guid.NewGuid() }]));
        Assert.True(history.CanRedo);
        Assert.Equal(source, history.Current.Single());

        history.Apply([changed]);
        Assert.False(history.CanRedo);
        Assert.False(history.Redo());
    }

    [Fact]
    [Trait("Acceptance", "T-MAP-06")]
    public void Current_and_initial_input_are_safe_snapshots()
    {
        var source = Shape(10);
        var initial = new List<MapShapeDraft> { source };
        var history = new MapEditHistory(100, 100, initial);
        initial.Clear();

        Assert.Single(history.Current);
        Assert.False(history.Current is List<MapShapeDraft>);
    }

    [Fact]
    public void Undo_keeps_the_last_hundred_edits_and_redo_restores_them()
    {
        var shape = Shape(0);
        var history = new MapEditHistory(200, 100, [shape]);
        for (var i = 1; i <= 120; i++)
            history.Apply([shape with { Bounds = shape.Bounds with { X = i } }]);

        for (var i = 0; i < 100; i++) Assert.True(history.Undo());
        Assert.False(history.Undo());
        Assert.Equal(20, Assert.Single(history.Current).Bounds.X);
        for (var i = 0; i < 100; i++) Assert.True(history.Redo());
        Assert.False(history.Redo());
        Assert.Equal(120, Assert.Single(history.Current).Bounds.X);
    }

    [Fact]
    public void PolygonAndRotationUseTheirVisibleContoursAndNeverReuseOldEvidence()
    {
        var vertices = new MapPoint[] { new(0, 0), new(1, 0), new(1, 0.4), new(0.4, 0.4), new(0.4, 1), new(0, 1) };
        var polygon = new MapPolygon(vertices);
        vertices[0] = new(0.8, 0.8);
        var shape = Shape(20, Guid.NewGuid(), Guid.NewGuid()) with { Polygon = polygon };
        Assert.True(shape.Contains(new(21, 18)));
        Assert.False(shape.Contains(new(28, 18)));
        var history = new MapEditHistory(100, 100, [shape]);
        history.Apply([shape with { RotationDegrees = 90 }]);
        var rotated = history.Current.Single();
        Assert.Null(rotated.VerificationRecordId);
        Assert.False(rotated.Contains(new(21, 18)));
        Assert.True(rotated.Contains(new(28, 18)));
        history.Duplicate(shape.ShapeId, Guid.NewGuid(), new(20, 0));
        Assert.Equal(polygon, history.Current[1].Polygon);
        Assert.Equal(90, history.Current[1].RotationDegrees);
        var marker = new MapMarkerDraft(Guid.NewGuid(), FacilityKind.Water, new(10, 20));
        history.ApplyMarkers([marker]);
        Assert.Throws<DomainValidationException>(() => history.ApplyMarkers([marker, marker]));
        Assert.True(history.Undo());
        Assert.Empty(history.Markers);
        Assert.Equal(2, history.Current.Count);
        Assert.True(history.Redo());
        Assert.Equal(marker, history.Markers.Single());
    }

    [Fact]
    public void RejectsDegenerateOrSelfIntersectingPolygonsAndRotatedCornersOutsideCanvas()
    {
        Assert.Throws<DomainValidationException>(() => new MapPolygon([new(0, 0), new(0, 1), new(0, 0)]));
        Assert.Throws<DomainValidationException>(() => new MapPolygon([new(0, 0), new(1, 1), new(0, 1), new(0.6, 0)]));
        Assert.Throws<DomainValidationException>(() => new MapPolygon([new(0, 0), new(0, 1), new(double.NaN, 0)]));
        var shape = Shape(0);
        var history = new MapEditHistory(100, 100, [shape]);
        Assert.Throws<DomainValidationException>(() => history.Apply([shape with { RotationDegrees = 45 }]));
        Assert.Equal(shape, history.Current.Single());
        Assert.False(history.CanUndo);
    }

    private static MapShapeDraft Shape(double x, Guid? burialSpaceId = null, Guid? verificationRecordId = null) =>
        new(Guid.NewGuid(), new(x, 10, 10, 10), burialSpaceId, verificationRecordId, 0);
}
