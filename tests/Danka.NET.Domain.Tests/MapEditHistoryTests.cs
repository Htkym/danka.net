using Danka.NET.Domain.Common;
using Danka.NET.Domain.Maps;

namespace Danka.NET.Domain.Tests;

public sealed class MapEditHistoryTests
{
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

    private static MapShapeDraft Shape(double x, Guid? burialSpaceId = null, Guid? verificationRecordId = null) =>
        new(Guid.NewGuid(), new(x, 10, 10, 10), burialSpaceId, verificationRecordId, 0);
}
