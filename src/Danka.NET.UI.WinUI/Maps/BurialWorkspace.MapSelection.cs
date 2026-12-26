using Danka.NET.Domain.Common;
using Danka.NET.Domain.Maps;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private void SelectMapShapes(IEnumerable<Guid> ids)
    {
        var selected = ids.Where(id => ShapeIndex.Find(id) is not null).ToHashSet();
        SelectMapShape(selected.Count == 0 ? null : selected.First());
        mapSelected = selected;
        mapEditVertices &= selected.Count == 1;
    }

    private void SelectAllShapes()
    {
        if (!MapEditable) return;
        SelectMapShapes(mapHistory.Current.Select(shape => shape.ShapeId));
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
            MapEditable && !MapDirty && linked ? Toolbar(
                Btn("MapBatchVerify", "一括で照合済みにする…", () => RequestMapAction(MapAction.ConfirmShape)),
                Btn("MapBatchFlag", "要確認に戻す…", () => RequestMapAction(MapAction.FlagShape))) : null,
            !linked ? Badge("未紐付けの図形を含むため一括照合できません。", true) : null,
            MapEditable ? Toolbar(
                AlignButton("左揃え", MapAlignment.Left),
                AlignButton("右揃え", MapAlignment.Right),
                AlignButton("上揃え", MapAlignment.Top),
                AlignButton("下揃え", MapAlignment.Bottom),
                AlignButton("横に等間隔", MapAlignment.HorizontalSpacing, count > 2),
                AlignButton("縦に等間隔", MapAlignment.VerticalSpacing, count > 2)) : null,
            MapEditable ? Toolbar(
                Btn("MapDuplicateSelection", "まとめて複製", DuplicateSelection, mapHistory.Current.Count + count <= 1000),
                Btn("MapDeleteSelection", "まとめて削除", RemoveSelection),
                Btn("MapClearSelection", "選択を解除", () => { SelectMapShape(null); Changed(); })) : null);
    }

    private Element AlignButton(string title, MapAlignment alignment, bool enabled = true) =>
        Btn("MapAlign" + alignment, title, () =>
        {
            if (!MapEditable) return;
            try { mapHistory.Align(mapSelected, alignment); Error = ""; }
            catch (DomainValidationException) { Error = "整列する余白がありません。図形の間隔や位置を確認してください。"; }
            Changed();
        }, enabled);

    private void RemoveSelection()
    {
        if (!MapEditable || mapSelected.Count == 0) return;
        mapHistory.Apply(mapHistory.Current.Where(s => !mapSelected.Contains(s.ShapeId)));
        SelectMapShape(null);
        Changed();
    }

    private void DuplicateSelection()
    {
        if (!MapEditable || mapSelected.Count == 0 || mapHistory.Current.Count + mapSelected.Count > 1000) return;
        var copies = mapHistory.Current.Where(s => mapSelected.Contains(s.ShapeId)).Select((shape, index) =>
        {
            var box = shape.Bounds;
            var visual = shape.VisualBounds();
            var x = Math.Min(16, Math.Max(0, mapContent.CanvasWidth - Math.Max(box.X + box.Width, visual.X + visual.Width)));
            var y = Math.Min(16, Math.Max(0, mapContent.CanvasHeight - Math.Max(box.Y + box.Height, visual.Y + visual.Height)));
            return shape with
            {
                ShapeId = Guid.NewGuid(), Bounds = box with { X = box.X + x, Y = box.Y + y },
                BurialSpaceId = null, VerificationRecordId = null, ZIndex = mapHistory.Current.Count + index
            };
        }).ToArray();
        try
        {
            mapHistory.Apply(mapHistory.Current.Concat(copies));
            SelectMapShapes(copies.Select(shape => shape.ShapeId));
            Error = "";
        }
        catch (DomainValidationException) { Error = "複製した図形が収まりません。図面内に余白を設けてください。"; }
        Changed();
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
        }
        catch (DomainValidationException) { Error = "選択した図形がすべて図面に収まる位置に移動してください。"; }
        Changed();
    }
}
