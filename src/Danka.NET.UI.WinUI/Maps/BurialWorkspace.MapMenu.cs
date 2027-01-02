using System.Numerics;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Maps;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;
using Native = Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private const string MapKeys = """
        F2 / ダブルクリック　ラベルを編集
        Ctrl+C / V / D　コピー / 貼り付け / 複製
        Ctrl+Z / Y / Shift+Z　元に戻す / やり直す
        矢印 / Shift+矢印　1ずつ / 10ずつ移動
        Ctrl+Shift+矢印　サイズを変更
        Tab / Shift+Tab　次 / 前の図形を選択
        Delete / Backspace　図形や目印を削除
        F / ＋ / －　全体表示 / 拡大 / 縮小
        Space+ドラッグ / Ctrl+矢印　図面を移動
        Alt+ドラッグ　吸着を一時解除
        Shift+回転　15度ずつ回転
        Esc　描画を中止 / 選択を解除
        """;

    private FlyoutBase? mapFlyout;

    private static Native.Flyout MapFlyout(string id, UIElement content) => new()
    {
        Content = content,
        FlyoutPresenterStyle = new Style(typeof(Native.FlyoutPresenter))
        {
            Setters = { new Setter(AutomationProperties.AutomationIdProperty, id) }
        }
    };

    private void ShowMapHelp()
    {
        if (mapCanvas is not { } canvas) return;
        mapFlyout?.Hide();
        mapFlyout = MapFlyout("MapHelpFlyout", new Native.TextBlock { Text = MapKeys });
        mapFlyout.ShowAt(canvas);
    }

    private bool TabletSlot(MapShapeDraft shape) => shape.BurialSpaceId is { } id &&
        mapSource?.Spaces.GetValueOrDefault(id)?.Input.Kind == BurialSpaceKind.MemorialTabletSlot;

    private void ToggleLock(MapShapeDraft shape)
    {
        if (!MapEditable || shape != MapShape || !InMapLayer(shape)) return;
        mapHistory.Apply(mapHistory.Current.Select(s => s.ShapeId == shape.ShapeId ? s with { IsLocked = !s.IsLocked } : s));
        if (!shape.IsLocked) SelectMapShape(null);
        MapEdited();
    }

    private void MapDoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        if (Busy || !MapEditable || mapCanvas is not { } canvas) return;
        args.Handled = true;
        if (mapTool == MapTool.Polygon) { ClosePolygon(); return; }
        if (mapTool != MapTool.Select) return;
        var position = args.GetPosition(canvas);
        var point = new Vector2((float)position.X, (float)position.Y);
        if (mapStructures && MapGeometry.HitMarker(mapCamera, point, mapHistory.Markers) is { } marker)
            SelectMarker(marker);
        else SelectMapShape(ShapeIndex.Hit(mapCamera, point, IsMapTarget)?.ShapeId);
        EditMapLabel();
    }

    private void EditMapLabel()
    {
        if (Busy || !MapEditable || mapCanvas is not { } canvas) return;
        var shape = MapShape;
        var marker = MapMarker;
        var versionId = mapSource?.Version.Id;
        if (shape is null && marker is null || shape is not null && !IsMapTarget(shape)) return;
        var box = shape?.VisualBounds();
        var at = box is { } b ? mapCamera.Screen(b.X + b.Width / 2, b.Y + b.Height / 2) :
            mapCamera.Screen(marker!.Position.X, marker.Position.Y);
        var input = new Native.TextBox
        {
            Width = 240, MaxLength = 256, Header = "ラベル", PlaceholderText = "空欄で自動表示",
            Text = shape?.LabelRaw ?? marker?.LabelRaw ?? ""
        };
        input.GotFocus += static (_, _) => JapaneseInput.SetOpen(true);
        AutomationProperties.SetAutomationId(input, "MapLabelEditor");
        AutomationProperties.SetName(input, "ラベル");
        var editor = MapFlyout("MapLabelFlyout", input);
        var composing = false;
        input.TextCompositionStarted += (_, _) => composing = true;
        input.TextCompositionEnded += (_, _) => composing = false;
        input.KeyDown += (_, args) =>
        {
            if (composing || args.Key is not (VirtualKey.Enter or VirtualKey.Escape)) return;
            args.Handled = true;
            if (args.Key == VirtualKey.Enter && mapFlyout == editor && canvas == mapCanvas && !Busy && MapEditable &&
                mapSource?.Version.Id == versionId && MapShape == shape && MapMarker == marker)
            {
                var text = string.IsNullOrWhiteSpace(input.Text) ? null : input.Text.Trim();
                if (text?.Any(char.IsControl) == true) { input.Header = "タブや改行は入力できません"; return; }
                if (shape is not null) ChangeMapShape(shape with { LabelRaw = text });
                else ChangeMarker(marker! with { LabelRaw = text });
            }
            editor.Hide();
        };
        editor.Opened += (_, _) =>
        {
            if (mapFlyout != editor || canvas != mapCanvas || !MapEditable) { editor.Hide(); return; }
            input.Focus(FocusState.Programmatic);
            input.SelectAll();
        };
        editor.Closed += (_, _) =>
        {
            if (mapFlyout != editor) return;
            mapFlyout = null;
            if (mapCanvas == canvas && !SessionToken.IsCancellationRequested) canvas.Focus(FocusState.Programmatic);
        };
        mapFlyout?.Hide();
        mapFlyout = editor;
        editor.ShowAt(canvas, new FlyoutShowOptions { Position = new Point(Math.Clamp(at.X, 0, mapSize.X), Math.Clamp(at.Y, 0, mapSize.Y)) });
    }

    private void MapRightTapped(object sender, RightTappedRoutedEventArgs args)
    {
        if (Busy || mapDrag is not null || mapCanvas is not { } canvas || !MapEditable || mapSource is not { } source) return;
        args.Handled = true;
        var position = args.GetPosition(canvas);
        var point = new Vector2((float)position.X, (float)position.Y);
        var world = MapWorld(point);
        CancelMapTool();
        var marker = mapStructures ? MapGeometry.HitMarker(mapCamera, point, mapHistory.Markers) : null;
        var shape = marker is null ? ShapeIndex.Hit(mapCamera, point, InMapLayer, includeLocked: true) : null;
        if (marker is not null) SelectMarker(marker);
        else if (shape is null || !mapSelected.Contains(shape.ShapeId)) SelectMapShape(shape?.ShapeId);
        var menu = new Native.MenuFlyout();
        void Item(string id, string text, Action execute, bool enabled = true, Native.MenuFlyoutSubItem? group = null)
        {
            var item = new Native.MenuFlyoutItem { Text = text, IsEnabled = enabled };
            AutomationProperties.SetAutomationId(item, "MapMenu" + id);
            item.Click += (_, _) =>
            {
                if (mapCanvas == canvas && !Busy && MapEditable && source.Version.Id == mapSource?.Version.Id &&
                    (shape is null || mapSelected.Contains(shape.ShapeId)) && marker == MapMarker) execute();
            };
            (group?.Items ?? menu.Items).Add(item);
        }
        Native.MenuFlyoutSubItem Group(string id, string text)
        {
            var group = new Native.MenuFlyoutSubItem { Text = text };
            AutomationProperties.SetAutomationId(group, "MapMenu" + id);
            menu.Items.Add(group);
            return group;
        }
        void Markers(Native.MenuFlyoutSubItem group)
        {
            foreach (var kind in Enum.GetValues<FacilityKind>())
                Item("Marker" + kind, FacilityMarker.Label(kind), () =>
                {
                    if (marker is not null) ChangeMarker(marker with { Kind = kind });
                    else PlaceMapShape(Preset.Marker, world, marker: kind);
                }, group: group);
        }

        if (shape is null && marker is null)
        {
            if (CanEdit) Item("Slot", $"ここに{SlotName}を追加", () => PlaceMapShape(Preset.Slot, world));
            Item("Frame", "ここに外枠（四角）を追加", () => PlaceMapShape(Preset.Frame, world));
            Item("Polygon", "多角形の枠を描く", () => { mapStructures = true; StartMapTool(MapTool.Polygon); AddCorner(point); });
            Item("Text", "ここに文字ラベルを追加", () => PlaceMapShape(Preset.Label, world));
            Markers(Group("Marker", "目印を追加"));
            Item("Paste", "貼り付け (Ctrl+V)", () => PasteShapes(mapClipboard, world), mapClipboard.Length > 0);
            Item("Fit", "全体を表示 (F)", () => { FitMap(); InvalidateCamera(); });
        }
        else if (mapSelected.Count > 1)
        {
            void Align(string name, MapAlignment alignment, int minimum = 2) =>
                Item("Align" + alignment, name, () => AlignSelection(alignment), mapSelected.Count >= minimum);
            Align("左揃え", MapAlignment.Left);
            Align("左右中央揃え", MapAlignment.HorizontalCenter);
            Align("右揃え", MapAlignment.Right);
            Align("上揃え", MapAlignment.Top);
            Align("上下中央揃え", MapAlignment.VerticalCenter);
            Align("下揃え", MapAlignment.Bottom);
            Align("横に等間隔で並べる", MapAlignment.HorizontalSpacing, 3);
            Align("縦に等間隔で並べる", MapAlignment.VerticalSpacing, 3);
            Align("サイズを揃える", MapAlignment.SameSize);
        }
        else if (shape is { Role: MapShapeRole.Structure })
        {
            Item("Grid", $"この枠の中に{SlotName}を並べる…", () => OpenGrid(shape));
            Item("Lock", shape.IsLocked ? "固定を解除" : "枠を固定する", () => ToggleLock(shape));
            if (!shape.IsLocked)
            {
                Item("Label", "ラベルを編集 (F2)", EditMapLabel);
                Item("Vertex", "角（頂点）を編集する", () =>
                {
                    mapTab = 0;
                    if (shape.Polygon is null) SetContour(shape, [new(0, 0), new(1, 0), new(1, 1), new(0, 1)]);
                    else { mapEditVertices = true; Changed(); }
                });
                Item("Corner", "L字にする", () => ChangeMapShape(shape with { Polygon = CornerPolygon }));
                Item("Back", "最背面へ送る", () => ChangeMapShape(shape with { ZIndex = BackZIndex }));
            }
        }
        else if (shape is { Role: MapShapeRole.Slot })
        {
            var tablet = TabletSlot(shape);
            Item("Label", tablet ? "ラベル・表書きを編集 (F2)" : "ラベル・番号を編集 (F2)", EditMapLabel);
            if (shape.BurialSpaceId is { } id && CanEdit)
            {
                if (tablet)
                {
                    Item("Assign", "故人・世帯の位牌を割り当てる…", () => OpenMapSpace(id));
                    Item("Swap", "別の位置と入れ替える…", () => { mapSwapSource = id; Changed(); });
                    if (CanCorrect) Item("Remove", "空きにする（位牌を外す）", () => RemoveMapTablet(id));
                }
                else
                {
                    Item("Rights", "世帯（使用権）・納骨を設定…", () => OpenMapSpace(id));
                    var usage = Group("Usage", "使用状況を変更");
                    Item("InUse", "使用中", () => SetMapUsage(id, UsageStatus.InUse), group: usage);
                    Item("Vacant", "空き", () => SetMapUsage(id, UsageStatus.Vacant), group: usage);
                    Item("Maintenance", "整備中", () => SetMapUsage(id, UsageStatus.UnderMaintenance), group: usage);
                }
            }
            Item("Details", "台帳の区画と結び付ける…", () => { mapInspector = true; SelectMapTab(0); });
        }
        else
        {
            Item("Label", "文字を編集 (F2)", EditMapLabel);
            var kinds = Group("Kind", "種類を変更");
            if (marker is not null) Markers(kinds);
            else if (shape is not null)
            {
                Item("Default", "標準", () => ChangeMapShape(shape with { StylePreset = MapShapeStyle.Default }), group: kinds);
                Item("Highlight", "強調", () => ChangeMapShape(shape with { StylePreset = MapShapeStyle.Highlight }), group: kinds);
                Item("Subtle", "淡色", () => ChangeMapShape(shape with { StylePreset = MapShapeStyle.Subtle }), group: kinds);
            }
        }
        if (marker is not null || shape is { IsLocked: false })
        {
            Item("Duplicate", mapSelected.Count > 1 ? "一括複製 (Ctrl+D)" : "複製 (Ctrl+D)", DuplicateSelection);
            if (shape is not null) Item("Copy", "コピー (Ctrl+C)", () => mapClipboard = SelectionCopies());
            Item("Delete", mapSelected.Count > 1 ? "一括削除 (Delete)" : "削除 (Delete)", RemoveSelection);
        }
        InvalidateMap();
        mapFlyout?.Hide();
        mapFlyout = menu;
        menu.ShowAt(canvas, new FlyoutShowOptions { Position = position });
    }
}
