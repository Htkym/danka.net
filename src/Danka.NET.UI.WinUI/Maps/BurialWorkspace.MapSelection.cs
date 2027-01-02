using Danka.NET.Domain.Common;
using Danka.NET.Domain.Maps;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private MapShapeDraft[] mapClipboard = [];

    private void SelectMapShapes(IEnumerable<Guid> ids)
    {
        var selected = ids.Where(id => ShapeIndex.Find(id) is { } shape && IsMapTarget(shape)).ToHashSet();
        SelectMapShape(selected.Count == 0 ? null : selected.First());
        mapSelected = selected;
        mapEditVertices &= selected.Count == 1;
    }

    private void SelectAllShapes()
    {
        if (!MapEditable) return;
        SelectMapShapes(mapHistory.Current.Where(IsMapTarget).Select(shape => shape.ShapeId));
        mapTab = 0;
        mapInspector = true;
        Changed();
    }

    private void ToggleShape(Guid id)
    {
        if (!MapEditable) return;
        SelectMapShapes(mapSelected.Contains(id) ? mapSelected.Where(item => item != id) : mapSelected.Append(id));
        mapTab = 0;
        mapInspector = true;
        Changed();
    }

    private Element SelectionPanel()
    {
        var count = mapSelected.Count;
        var linked = mapSelected.All(id => ShapeIndex.Find(id)?.BurialSpaceId is not null);
        return VStack(10, Label($"{count}件を選択中", 16, true),
            MapEditable && !MapDirty && linked && mapSource!.Version.Status == MapRevisionStatus.Draft ? Toolbar(
                Btn("MapBatchVerify", "一括で照合済みにする…", () => RequestMapAction(MapAction.ConfirmShape)),
                Btn("MapBatchFlag", "要確認に戻す…", () => RequestMapAction(MapAction.FlagShape))) : null,
            !linked && !mapStructures ? Badge("区画が未設定の図形は、まとめて照合できません。", true) : null,
            MapEditable ? Toolbar(
                AlignButton("左揃え", MapAlignment.Left),
                AlignButton("左右中央揃え", MapAlignment.HorizontalCenter),
                AlignButton("右揃え", MapAlignment.Right),
                AlignButton("上揃え", MapAlignment.Top),
                AlignButton("上下中央揃え", MapAlignment.VerticalCenter),
                AlignButton("下揃え", MapAlignment.Bottom),
                AlignButton("サイズを揃える", MapAlignment.SameSize),
                AlignButton("横に等間隔", MapAlignment.HorizontalSpacing, count > 2),
                AlignButton("縦に等間隔", MapAlignment.VerticalSpacing, count > 2)) : null,
            MapEditable ? Toolbar(
                Btn("MapDuplicateSelection", "まとめて複製", DuplicateSelection, mapHistory.Current.Count + count <= 1000),
                Btn("MapDeleteSelection", "まとめて削除", RemoveSelection),
                Btn("MapClearSelection", "選択を解除", () => { SelectMapShape(null); Changed(); })) : null);
    }

    private Element AlignButton(string title, MapAlignment alignment, bool enabled = true) =>
        Btn("MapAlign" + alignment, title, () => AlignSelection(alignment), enabled);

    private void AlignSelection(MapAlignment alignment)
    {
        if (!MapEditable) return;
        try { mapHistory.Align(mapSelected, alignment); Error = ""; MapEdited(); }
        catch (DomainValidationException) { Error = "整列する余白がありません。図形の間隔や位置を確認してください。"; Changed(); }
    }

    private void RemoveSelection()
    {
        if (!MapEditable) return;
        if (MapMarker is { } marker) { DeleteMarker(marker.Id); return; }
        if (mapSelected.Count == 0 || MapShape is not { } selected || !IsMapTarget(selected)) return;
        mapHistory.Apply(mapHistory.Current.Where(s => !mapSelected.Contains(s.ShapeId)));
        SelectMapShape(null);
        MapEdited();
    }

    private MapShapeDraft[] SelectionCopies() =>
        mapHistory.Current.Where(s => mapSelected.Contains(s.ShapeId) && IsMapTarget(s)).ToArray();

    private void DuplicateSelection()
    {
        if (!MapEditable) return;
        if (MapMarker is { } marker)
        {
            markerKind = marker.Kind;
            PlaceFacility(new(Math.Min(mapContent.CanvasWidth, marker.Position.X + 16),
                Math.Min(mapContent.CanvasHeight, marker.Position.Y + 16)), marker.LabelRaw);
            return;
        }
        PasteShapes(SelectionCopies());
    }

    private void PasteShapes(MapShapeDraft[] copies, MapPoint? point = null)
    {
        if (!MapEditable || copies.Length == 0) return;
        var boxes = copies.SelectMany(s => new[] { s.Bounds, s.VisualBounds() }).ToArray();
        var x = boxes.Min(b => b.X);
        var y = boxes.Min(b => b.Y);
        var right = boxes.Max(b => b.X + b.Width);
        var bottom = boxes.Max(b => b.Y + b.Height);
        var offset = new MapPoint(Math.Clamp(point?.X - (right + x) / 2 ?? 16, -x, Math.Max(-x, mapContent.CanvasWidth - right)),
            Math.Clamp(point?.Y - (bottom + y) / 2 ?? 16, -y, Math.Max(-y, mapContent.CanvasHeight - bottom)));
        try
        {
            var pasted = mapHistory.Paste(copies, offset);
            if (pasted.FirstOrDefault(s => s.Role != MapShapeRole.Annotation) is { } first)
                mapStructures = first.Role == MapShapeRole.Structure;
            SelectMapShapes(pasted.Select(s => s.ShapeId));
            Error = "";
            MapEdited();
        }
        catch (DomainValidationException) { Error = "図面の範囲と図形の数（上限1,000件）を確認してください。"; Changed(); }
    }

    private void MoveSelection(double dx, double dy)
    {
        if (!MapEditable || mapSelected.Count < 2) return;
        try
        {
            mapHistory.Apply(mapHistory.Current.Select(shape => !mapSelected.Contains(shape.ShapeId) ? shape : shape with
            {
                Bounds = shape.Bounds with { X = shape.Bounds.X + dx, Y = shape.Bounds.Y + dy }
            }));
            Error = "";
            MapEdited();
        }
        catch (DomainValidationException) { Error = "選択した図形がすべて図面に収まる位置に移動してください。"; }
        Changed();
    }
}
