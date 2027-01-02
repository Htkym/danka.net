using System.Numerics;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Common;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private enum Preset { Empty, Slot, Frame, Corner, Shelf, Path, Label, Marker }
    private sealed record MapDrop(Guid DocumentId, Preset Preset, Guid? Space, FacilityKind? Marker);
    private bool mapStructures;
    private bool mapPaletteVisible = true;
    private bool ShowMapPalette => MapEditable && mapPaletteVisible && (!Narrow || !mapInspector);
    private bool TabletSite => catalog.Site?.Input.Kind == BurialSiteKind.MemorialHall;
    private string SlotName => TabletSite ? "位牌位置" : catalog.Site?.Input.Kind == BurialSiteKind.Columbarium ? "納骨壇" : "墓所";
    private MapDrop? mapDrop;
    private MapPoint[] mapCorners = [];
    private Guid? mapSwapSource;
    private Vector2? mapPointer;

    private bool InMapLayer(MapShapeDraft shape) => shape.Role == MapShapeRole.Annotation ||
        (shape.Role == MapShapeRole.Structure) == mapStructures;

    private bool IsMapTarget(MapShapeDraft shape) => !shape.IsLocked && InMapLayer(shape);

    private void SetMapMode(bool structures)
    {
        CancelMapTool();
        mapStructures = structures;
        SelectMapShape(null);
        mapTab = 0;
        Changed();
    }

    private void CancelMapTool()
    {
        mapTool = MapTool.Select;
        mapCorners = [];
        mapDrop = null;
        mapSwapSource = null;
    }

    private Element PlacementPalette()
    {
        Element Tool(Preset preset, string name, Guid? id = null, FacilityKind? marker = null)
        {
            var drop = new MapDrop(mapSource!.Document.Id, preset, id, marker);
            var key = "MapPalette" + (id?.ToString("N") ?? marker?.ToString() ?? preset.ToString());
            return Btn(key, name, () =>
            {
                StartMapTool(MapTool.Draw);
                mapDrop = drop;
            }, primary: mapDrop == drop).HAlign(HorizontalAlignment.Stretch).ToolTip(name)
                .Set(button => button.Tag = drop)
                .OnMount(button => button.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(DropMapItem), true))
                .OnUnmount(button => button.RemoveHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(DropMapItem)));
        }

        var items = new List<Element> { Label("配置パレット", 16, true) };
        if (mapStructures)
        {
            items.Add(Tool(Preset.Frame, "四角の枠"));
            items.Add(Tool(Preset.Corner, "L字の枠"));
            items.Add(Btn("MapPalettePolygon", "多角形", () => StartMapTool(MapTool.Polygon),
                primary: mapTool == MapTool.Polygon).HAlign(HorizontalAlignment.Stretch));
            items.Add(Tool(Preset.Shelf, "位牌棚・区域枠"));
            items.Add(Tool(Preset.Path, "通路"));
            items.Add(Tool(Preset.Label, "文字ラベル"));
            items.Add(Label("目印", 14, true));
            foreach (var marker in Enum.GetValues<FacilityKind>().Where(k => k != FacilityKind.Path))
                items.Add(Tool(Preset.Marker, FacilityMarker.Label(marker), marker: marker));
        }
        else
        {
            if (CanEdit) items.Add(Tool(Preset.Slot, $"＋ 新しい{SlotName}を置く"));
            items.Add(Tool(Preset.Label, "文字ラベル"));
            items.Add(Btn("MapPaletteGrid", "マス目をまとめて作る", () => StartMapTool(MapTool.Grid))
                .HAlign(HorizontalAlignment.Stretch));
            items.Add(Btn("MapPaletteRange", "範囲選択", () => StartMapTool(MapTool.Range)).HAlign(HorizontalAlignment.Stretch));
            var placed = mapHistory.Current.Select(s => s.BurialSpaceId).OfType<Guid>().ToHashSet();
            var rows = Spaces.Where(s => !s.IsDeleted && !placed.Contains(s.Id) && catalog.Tree.Contains(catalog.Scope, s.Input.NumberingScopeNodeId)).ToArray();
            items.Add(Label($"未配置の{SlotName}　{rows.Length} 件", 14, true));
            if (rows.Length > 0)
                items.Add(VirtualList(rows.Length, i => Tool(Preset.Slot, rows[i].Input.CodeRaw, rows[i].Id),
                    i => rows[i].Id.ToString("N"), itemHeight: 40).Height(Math.Clamp(rows.Length * 40, 40, 320)));
        }
        return FormScroll(VStack(6, [.. items])).Margin(right: 8);
    }

    private void DropMapItem(object sender, PointerRoutedEventArgs args)
    {
        if (Busy || !MapEditable || mapCanvas is not { } canvas || sender is not FrameworkElement { Tag: MapDrop item } ||
            item.DocumentId != mapSource?.Document.Id) return;
        var pointer = args.GetCurrentPoint(canvas);
        if (pointer.Properties.PointerUpdateKind != Microsoft.UI.Input.PointerUpdateKind.LeftButtonReleased) return;
        var point = MapPosition(pointer);
        if (point.X < 0 || point.Y < 0 || point.X >= canvas.ActualWidth || point.Y >= canvas.ActualHeight) return;
        CancelMapTool();
        PlaceMapShape(item.Preset, MapWorld(point), item.Space, item.Marker);
        canvas.Focus(FocusState.Programmatic);
    }

    private void PlaceMapShape(Preset preset, MapPoint center, Guid? space = null, FacilityKind? marker = null,
        MapRectangle? drawn = null, MapPolygon? polygon = null)
    {
        if (!MapEditable || Busy) return;
        if (marker is { } kind)
        {
            markerKind = kind;
            PlaceFacility(center);
            return;
        }
        if (mapHistory.Current.Count >= 1000)
        {
            Error = "図形は1枚につき1,000件までです。";
            Changed();
            return;
        }
        var role = preset switch
        {
            Preset.Slot or Preset.Empty => MapShapeRole.Slot,
            Preset.Label => MapShapeRole.Annotation,
            _ => MapShapeRole.Structure
        };
        if (role != MapShapeRole.Annotation) mapStructures = role == MapShapeRole.Structure;
        var style = preset switch
        {
            Preset.Frame or Preset.Corner => MapShapeStyle.SiteOutline,
            Preset.Shelf => TabletSite ? MapShapeStyle.ShelfFrame : MapShapeStyle.AreaZone,
            Preset.Path => MapShapeStyle.Pathway,
            _ => MapShapeStyle.Default
        };
        if (preset == Preset.Corner) polygon = CornerPolygon;
        var (w, h) = preset switch
        {
            Preset.Label => (120d, 32d),
            Preset.Path => (220d, 28d),
            Preset.Slot or Preset.Empty => (80d, 48d),
            _ => (320d, 180d)
        };
        w = Math.Min(w, mapContent.CanvasWidth);
        h = Math.Min(h, mapContent.CanvasHeight);
        var box = drawn ?? new MapRectangle(Math.Clamp(center.X - w / 2, 0, mapContent.CanvasWidth - w),
            Math.Clamp(center.Y - h / 2, 0, mapContent.CanvasHeight - h), w, h);
        var shape = new MapShapeDraft(Guid.NewGuid(), box, space, null, mapHistory.Current.Count, Polygon: polygon, Role: role,
            LocationNodeId: preset == Preset.Shelf ? catalog.Scope : null, LabelRaw: preset == Preset.Label ? "文字" : null, StylePreset: style);
        if (preset == Preset.Slot && space is null)
            Run(ct => AddMapSlotAsync(shape, center, ct));
        else if (space is null || mapSource!.Spaces.ContainsKey(space.Value))
            AppendShape(shape);
    }

    private static readonly MapPolygon CornerPolygon = new((MapPoint[])[new(0, 0), new(1, 0), new(1, 0.5), new(0.5, 0.5), new(0.5, 1), new(0, 1)]);

    private int BackZIndex => (int)Math.Max(int.MinValue, (long)mapHistory.Current.Select(s => s.ZIndex).DefaultIfEmpty(0).Min() - 1);

    private void AppendShape(MapShapeDraft shape)
    {
        if (shape.BurialSpaceId.HasValue && mapHistory.Current.Any(s => s.BurialSpaceId == shape.BurialSpaceId))
        {
            Error = "この区画はすでに図面にあります。";
            Changed();
            return;
        }
        if (shape.Role == MapShapeRole.Structure)
            shape = shape with { ZIndex = BackZIndex };
        mapHistory.Apply(mapHistory.Current.Append(shape));
        SelectMapShape(shape.ShapeId);
        Error = "";
        MapEdited();
        if (shape.Role == MapShapeRole.Annotation) EditMapLabel();
    }

    private async Task AddMapSlotAsync(MapShapeDraft shape, MapPoint center, CancellationToken ct)
    {
        if (!CanEdit || !await FlushMapBeforeCommandAsync(ct) || mapSource is not { } source) return;
        var scope = ShapeIndex.Hit(mapCamera, mapCamera.Screen(center.X, center.Y),
            s => s.Role == MapShapeRole.Structure && s.LocationNodeId.HasValue, includeLocked: true)?.LocationNodeId ??
            catalog.Scope ?? catalog.Site!.RootNodeId;
        var codes = source.Spaces.Values.Where(s => s.Input.NumberingScopeNodeId == scope)
            .Select(s => SearchText.Identity(s.Input.CodeRaw)).ToHashSet();
        var first = 1;
        while (codes.Contains(SearchText.Identity(first.ToString("D2")))) first++;
        var ids = await RegisterMapSlotsAsync(new("", first, 2, 1), scope, ct);
        EnsureActive(ct);
        if (mapSource?.Version.Id != source.Version.Id || SiteId != source.Document.BurialSiteId || !MapEditable) throw MapChanged();
        RefreshMapLabels();
        AppendShape(shape with { BurialSpaceId = ids.Single() });
    }

    private void AddCorner(Vector2 point)
    {
        if (mapCorners.Length > 0)
        {
            var first = mapCamera.Screen(mapCorners[0].X, mapCorners[0].Y);
            if (mapCorners.Length >= 3 && Vector2.DistanceSquared(first, point) <= 64)
            {
                ClosePolygon();
                return;
            }
            var last = mapCamera.Screen(mapCorners[^1].X, mapCorners[^1].Y);
            if (Vector2.DistanceSquared(last, point) < 16) return;
        }
        if (mapCorners.Length < MapPolygon.MaxVertices) mapCorners = [.. mapCorners, MapWorld(point)];
        else Error = "角は64個までです。Enter で閉じるか Esc で中止してください。";
        InvalidateMap();
    }

    private void ClosePolygon()
    {
        if (mapTool != MapTool.Polygon || mapCorners.Length < 3) return;
        var left = mapCorners.Min(p => p.X);
        var top = mapCorners.Min(p => p.Y);
        var box = new MapRectangle(left, top, mapCorners.Max(p => p.X) - left, mapCorners.Max(p => p.Y) - top);
        try
        {
            var polygon = new MapPolygon(mapCorners.Select(p => new MapPoint((p.X - left) / box.Width, (p.Y - top) / box.Height)).ToArray());
            CancelMapTool();
            PlaceMapShape(Preset.Frame, default, drawn: box, polygon: polygon);
        }
        catch (DomainValidationException)
        {
            Error = "辺が交差しないように角を指定してください。Esc でやり直せます。";
            Changed();
        }
    }

    private MapPoint MapWorld(Vector2 point)
    {
        var world = mapCamera.World(point);
        return new(Math.Clamp(world.X, 0, mapContent.CanvasWidth), Math.Clamp(world.Y, 0, mapContent.CanvasHeight));
    }
}
